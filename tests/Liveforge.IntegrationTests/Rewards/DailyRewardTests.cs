using System.Net;
using Liveforge.Application.Rewards;
using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;
using Liveforge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.IntegrationTests.Rewards;

public sealed class DailyRewardTests(LiveforgeApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task ConcurrentClaims_PayOnce_AndAllGetTheSameReward()
    {
        var player = await RewardsApi.ForNewPlayerAsync(factory);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => player.ClaimDailyAsync()));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        var claims = await Task.WhenAll(responses.Select(RewardsApi.ReadAsync<DailyClaim>));
        claims.Count(c => c.Reward.ClaimedNow).ShouldBe(1);
        responses.Count(r => r.Headers.Contains("Idempotent-Replayed")).ShouldBe(9);
        claims.Select(c => c.Reward.RewardId).Distinct().Count().ShouldBe(1);
        claims.ShouldAllBe(c => c.StreakDay == 1 && c.Reward.BalanceAfter == Wallet.WelcomeGrant + 50);

        (await player.BalanceAsync()).ShouldBe(Wallet.WelcomeGrant + 50);
        (await LedgerAsync(player.PlayerId)).ShouldBe([(LedgerReason.WelcomeGrant, 1_000L), (LedgerReason.Grant, 50L)]);
    }

    [Fact]
    public async Task ClaimingAgainLater_ReturnsTheFirstClaim_AndTheStatusSaysClaimed()
    {
        var player = await RewardsApi.ForNewPlayerAsync(factory);
        var first = await RewardsApi.ReadAsync<DailyClaim>(await player.ClaimDailyAsync());

        var again = await RewardsApi.ReadAsync<DailyClaim>(await player.ClaimDailyAsync());

        again.ShouldBe(first with { Reward = first.Reward with { ClaimedNow = false } });
        var status = await player.DailyStatusAsync();
        status.ClaimedToday.ShouldBeTrue();
        status.CurrentStreak.ShouldBe(1);
        status.NextStreakDay.ShouldBe(2);
        status.NextClaimAt.ShouldBe(first.NextClaimAt);
        (await player.InboxAsync()).ShouldBeEmpty(); // daily rewards are paid on claim, not left in the inbox
    }

    [Fact]
    public async Task AStreakFromYesterday_Continues_AndDaySevenPaysTheBigReward()
    {
        var player = await RewardsApi.ForNewPlayerAsync(factory);
        await SeedStreakAsync(player.PlayerId, lastDay: Today.AddDays(-1), days: 6);

        (await player.DailyStatusAsync()).ShouldSatisfyAllConditions(
            s => s.CurrentStreak.ShouldBe(6),
            s => s.NextStreakDay.ShouldBe(7),
            s => s.NextAmount.ShouldBe(500));

        var claim = await RewardsApi.ReadAsync<DailyClaim>(await player.ClaimDailyAsync());

        claim.StreakDay.ShouldBe(7);
        claim.Reward.Amount.ShouldBe(500);
        (await player.BalanceAsync()).ShouldBe(Wallet.WelcomeGrant + 500);
    }

    [Fact]
    public async Task AMissedDay_RestartsTheStreak_ButKeepsTheLongest()
    {
        var player = await RewardsApi.ForNewPlayerAsync(factory);
        await SeedStreakAsync(player.PlayerId, lastDay: Today.AddDays(-2), days: 5);

        (await player.DailyStatusAsync()).CurrentStreak.ShouldBe(0);
        var claim = await RewardsApi.ReadAsync<DailyClaim>(await player.ClaimDailyAsync());

        claim.StreakDay.ShouldBe(1);
        var status = await player.DailyStatusAsync();
        status.CurrentStreak.ShouldBe(1);
        status.LongestStreak.ShouldBe(5);
    }

    [Fact]
    public async Task Rewards_RequireAuthentication()
    {
        var client = factory.CreateClient();

        (await client.GetAsync("/api/v1/rewards/daily", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.PostAsync("/api/v1/rewards/daily/claim", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>A streak of <paramref name="days"/> consecutive claims ending on <paramref name="lastDay"/>.</summary>
    private async Task SeedStreakAsync(Guid playerId, DateOnly lastDay, int days)
    {
        var streak = DailyStreak.Start(playerId);
        for (var day = lastDay.AddDays(1 - days); day <= lastDay; day = day.AddDays(1))
        {
            streak.Claim(day, DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        db.DailyStreaks.Add(streak);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<List<(LedgerReason, long)>> LedgerAsync(Guid playerId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        var entries = await db.LedgerEntries.AsNoTracking().Where(e => e.PlayerId == playerId).OrderBy(e => e.Sequence).ToListAsync(Ct);
        return entries.Select(e => (e.Reason, e.Amount)).ToList();
    }
}
