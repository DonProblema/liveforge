using System.Net;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Rewards;
using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;
using Liveforge.Infrastructure.Persistence;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.IntegrationTests.Rewards;

public sealed class SeasonPrizeTests(LiveforgeApiFactory factory)
{
    private readonly LeaderboardTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ClosingASeason_PutsPrizesInTheTopFinishersInboxes_Once()
    {
        var (key, players) = await PlayedSeasonAsync(scores: [100, 400, 300, 200]);
        var season = await _data.CurrentSeasonAsync(key);
        await _data.CloseSeasonAsync(key);

        // Several instances racing on the same season: one grants, the others find it done.
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => GrantAsync(season.Id)));
        results.Count(r => r == 4).ShouldBe(1);
        results.Count(r => r is null).ShouldBe(3);
        (await GrantAsync(season.Id)).ShouldBeNull();

        // Final ranks: 400 → 1st, 300 → 2nd, 200 → 3rd, 100 → 4th.
        (await PrizesAsync(players[1])).ShouldBe([5_000L]);
        (await PrizesAsync(players[2])).ShouldBe([2_500L]);
        (await PrizesAsync(players[3])).ShouldBe([2_500L]);
        (await PrizesAsync(players[0])).ShouldBe([1_000L]);

        var inbox = await players[1].InboxAsync();
        inbox.Single().Kind.ShouldBe(RewardKind.SeasonPrize);
        inbox.Single().Description.ShouldBe("Test board, season 1: finished #1");
    }

    [Fact]
    public async Task APrize_ClaimedConcurrently_PaysOnce_AndLeavesTheInbox()
    {
        var (key, players) = await PlayedSeasonAsync(scores: [100]);
        var season = await _data.CurrentSeasonAsync(key);
        await _data.CloseSeasonAsync(key);
        await GrantAsync(season.Id);
        var winner = players[0];
        var prize = (await winner.InboxAsync()).Single();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => winner.ClaimAsync(prize.Id)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        var claims = await Task.WhenAll(responses.Select(RewardsApi.ReadAsync<RewardClaim>));
        claims.Count(c => c.ClaimedNow).ShouldBe(1);
        claims.ShouldAllBe(c => c.BalanceAfter == Wallet.WelcomeGrant + 5_000);
        (await winner.BalanceAsync()).ShouldBe(Wallet.WelcomeGrant + 5_000);
        (await winner.InboxAsync()).ShouldBeEmpty();
        (await GrantCountInLedgerAsync(winner.PlayerId, prize.Id)).ShouldBe(1);
    }

    [Fact]
    public async Task SomeoneElsesPrize_IsNotFound()
    {
        var (key, players) = await PlayedSeasonAsync(scores: [100]);
        var season = await _data.CurrentSeasonAsync(key);
        await _data.CloseSeasonAsync(key);
        await GrantAsync(season.Id);
        var prize = (await players[0].InboxAsync()).Single();
        var other = await RewardsApi.ForNewPlayerAsync(factory);

        (await other.ClaimAsync(prize.Id)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.ClaimAsync(Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await players[0].InboxAsync()).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AnActiveSeason_IsNeverGranted()
    {
        var (key, players) = await PlayedSeasonAsync(scores: [100]);
        var season = await _data.CurrentSeasonAsync(key);

        (await GrantAsync(season.Id)).ShouldBeNull();
        (await players[0].InboxAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheRolloverJob_GrantsClosedSeasons()
    {
        var (key, players) = await PlayedSeasonAsync(scores: [100, 200]);
        var season = await _data.CurrentSeasonAsync(key);
        await _data.CloseSeasonAsync(key);

        // Other tests close seasons too; the job works through every closed season, oldest first, in batches.
        for (var tick = 0; tick < 50 && !await IsGrantedAsync(season.Id); tick++)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GrantSeasonPrizesHandler>().HandleAsync(Ct);
        }

        (await IsGrantedAsync(season.Id)).ShouldBeTrue();
        (await PrizesAsync(players[1])).ShouldBe([5_000L]);
        (await PrizesAsync(players[0])).ShouldBe([2_500L]);
    }

    private async Task<(string Key, List<RewardsApi> Players)> PlayedSeasonAsync(long[] scores)
    {
        var key = await _data.CreateLeaderboardAsync();
        var players = new List<RewardsApi>();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < scores.Length; i++)
        {
            var player = await RewardsApi.ForNewPlayerAsync(factory);
            await _data.RecordAsync(key, player.PlayerId, scores[i], now.AddSeconds(i - scores.Length));
            players.Add(player);
        }

        return (key, players);
    }

    private async Task<int?> GrantAsync(Guid seasonId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISeasonPrizeStore>()
            .GrantAsync(seasonId, SeasonPrizeTable.Tiers, Currency.Coins, DateTimeOffset.UtcNow, Ct);
    }

    private static async Task<List<long>> PrizesAsync(RewardsApi player) =>
        (await player.InboxAsync()).Where(r => r.Kind == RewardKind.SeasonPrize).Select(r => r.Amount).ToList();

    private async Task<bool> IsGrantedAsync(Guid seasonId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        return await db.Seasons.AsNoTracking()
            .AnyAsync(s => s.Id == seasonId && EF.Property<DateTimeOffset?>(s, "PrizesGrantedAt") != null, Ct);
    }

    private async Task<int> GrantCountInLedgerAsync(Guid playerId, Guid rewardId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        return await db.LedgerEntries.CountAsync(e => e.PlayerId == playerId && e.ReferenceId == rewardId, Ct);
    }
}
