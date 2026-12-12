using System.Reflection;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Rewards;
using Liveforge.Domain.Common;
using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;
using Liveforge.UnitTests.Economy;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Liveforge.UnitTests.Rewards;

public sealed class RewardHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryEconomy _economy;
    private readonly InMemoryRewards _rewards = new();
    private readonly RewardsUnitOfWork _unitOfWork;
    private readonly Guid _player = Guid.CreateVersion7();

    public RewardHandlerTests()
    {
        _economy = new InMemoryEconomy([], _clock);
        _unitOfWork = new RewardsUnitOfWork(_economy, _rewards);
    }

    private Task<Result<DailyClaim>> ClaimDailyAsync() =>
        new ClaimDailyRewardHandler(_rewards, _rewards, _economy, _unitOfWork, _clock, NullLogger<ClaimDailyRewardHandler>.Instance)
            .HandleAsync(_player, CancellationToken.None);

    private Task<DailyRewardStatus> StatusAsync() =>
        new GetDailyRewardStatusHandler(_rewards, _clock).HandleAsync(_player, CancellationToken.None);

    private Task<Result<RewardClaim>> ClaimAsync(Guid rewardId, Guid? player = null) =>
        new ClaimRewardHandler(_rewards, _economy, _unitOfWork, _clock).HandleAsync(player ?? _player, rewardId, CancellationToken.None);

    [Fact]
    public async Task DailyClaim_PaysDayOne_AndWritesTheLedger()
    {
        var claim = (await ClaimDailyAsync()).Value;

        claim.StreakDay.ShouldBe(1);
        claim.Reward.ClaimedNow.ShouldBeTrue();
        claim.Reward.Amount.ShouldBe(DailyRewardSchedule.WeeklyCoins[0]);
        claim.Reward.BalanceAfter.ShouldBe(Wallet.WelcomeGrant + 50);
        claim.NextClaimAt.ShouldBe(new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero));
        _economy.Ledger[^1].Reason.ShouldBe(LedgerReason.Grant);
        _economy.Ledger[^1].ReferenceId.ShouldBe(claim.Reward.RewardId);
        _economy.Ledger.Sum(e => e.Amount).ShouldBe(_economy.Wallets.Single().Balance);
        _unitOfWork.Commits.ShouldBe(1);
    }

    [Fact]
    public async Task DailyClaim_TwiceOnTheSameDay_PaysOnce_AndReturnsTheSameResult()
    {
        var first = (await ClaimDailyAsync()).Value;
        _clock.Advance(TimeSpan.FromHours(11));

        var second = (await ClaimDailyAsync()).Value;

        second.Reward.ClaimedNow.ShouldBeFalse();
        second.ShouldBe(first with { Reward = first.Reward with { ClaimedNow = false } });
        _economy.Wallets.Single().Balance.ShouldBe(Wallet.WelcomeGrant + 50);
        _unitOfWork.Commits.ShouldBe(1);
    }

    [Fact]
    public async Task DailyClaim_OnConsecutiveDays_FollowsTheSchedule_AndAGapRestarts()
    {
        var paid = new List<(int Day, long Amount)>();
        for (var i = 0; i < 8; i++)
        {
            var claim = (await ClaimDailyAsync()).Value;
            paid.Add((claim.StreakDay, claim.Reward.Amount));
            _clock.Advance(TimeSpan.FromDays(1));
        }

        paid.ShouldBe([(1, 50L), (2, 75L), (3, 100L), (4, 150L), (5, 200L), (6, 250L), (7, 500L), (8, 50L)]);

        _clock.Advance(TimeSpan.FromDays(1)); // a missed day
        (await ClaimDailyAsync()).Value.StreakDay.ShouldBe(1);
        _rewards.Streaks.Single().Longest.ShouldBe(8);
    }

    [Fact]
    public async Task DailyClaim_AfterAConcurrentChange_IsRetried_AndPaysOnce()
    {
        _unitOfWork.FailNextCommitWith = new ConcurrencyConflictException("streak changed");

        var claim = (await ClaimDailyAsync()).Value;

        claim.Reward.ClaimedNow.ShouldBeTrue();
        _unitOfWork.Discards.ShouldBe(1);
        _economy.Wallets.Single().Balance.ShouldBe(Wallet.WelcomeGrant + 50);
        _rewards.Committed.Count.ShouldBe(1);
        _rewards.Streaks.Single().Current.ShouldBe(1);
    }

    [Fact]
    public async Task DailyClaim_LosingARaceToTheSameClaim_ReplaysTheWinner()
    {
        // The other request commits today's claim between our read and our commit.
        _unitOfWork.FailNextCommitWith = new UniqueConstraintViolationException(
            "duplicate", "ix_rewards_player_id_source_key", new InvalidOperationException());
        _unitOfWork.OnDiscard = () =>
        {
            var (wallet, _) = Wallet.Open(_player, Currency.Coins, _clock.GetUtcNow());
            var reward = Reward.Create(
                _player, RewardKind.DailyLogin, Reward.DailySourceKey(new DateOnly(2026, 12, 10)), new Price(Currency.Coins, 50), "Daily", _clock.GetUtcNow()).Value;
            reward.Claim(wallet, _clock.GetUtcNow());
            _rewards.Committed.Add(reward);
        };

        var claim = (await ClaimDailyAsync()).Value;

        claim.Reward.ClaimedNow.ShouldBeFalse();
        _economy.Ledger.Count(e => e.Reason == LedgerReason.Grant).ShouldBe(0);
    }

    [Fact]
    public async Task DailyClaim_WhenAConcurrentClaimCommitsAfterTheRewardLookup_ReplaysIt()
    {
        // The other request commits its streak and reward after we found no reward, but before we read the streak.
        var other = new ClaimDailyRewardHandler(_rewards, _rewards, _economy, _unitOfWork, _clock, NullLogger<ClaimDailyRewardHandler>.Instance);
        _rewards.AfterNextSourceLookup = () => other.HandleAsync(_player, CancellationToken.None).GetAwaiter().GetResult();

        var claim = await ClaimDailyAsync();

        claim.IsSuccess.ShouldBeTrue(claim.Error?.Code);
        claim.Value.Reward.ClaimedNow.ShouldBeFalse();
        claim.Value.StreakDay.ShouldBe(1);
        _economy.Ledger.Count(e => e.Reason == LedgerReason.Grant).ShouldBe(1);
    }

    [Fact]
    public async Task DailyStatus_ShowsWhatTheNextClaimPays_AndABrokenStreak()
    {
        var fresh = await StatusAsync();
        fresh.ShouldBe(fresh with { CurrentStreak = 0, ClaimedToday = false, NextStreakDay = 1, NextAmount = 50 });
        fresh.Schedule.ShouldBe(DailyRewardSchedule.WeeklyCoins);

        await ClaimDailyAsync();
        var claimed = await StatusAsync();
        claimed.CurrentStreak.ShouldBe(1);
        claimed.ClaimedToday.ShouldBeTrue();
        claimed.NextStreakDay.ShouldBe(2);
        claimed.NextAmount.ShouldBe(75);
        claimed.NextClaimAt.ShouldBe(new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero));

        _clock.Advance(TimeSpan.FromDays(1));
        (await StatusAsync()).ShouldBe(claimed with
        {
            ClaimedToday = false,
            NextClaimAt = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero),
        });

        _clock.Advance(TimeSpan.FromDays(1)); // yesterday was missed
        var broken = await StatusAsync();
        broken.CurrentStreak.ShouldBe(0);
        broken.LongestStreak.ShouldBe(1);
        broken.NextStreakDay.ShouldBe(1);
    }

    [Fact]
    public async Task InboxReward_IsListed_ClaimedOnce_AndThenLeavesTheInbox()
    {
        var prize = _rewards.Grant(_player, 2_500, _clock.GetUtcNow());
        (await new ListPendingRewardsHandler(_rewards).HandleAsync(_player, CancellationToken.None))
            .Select(r => r.Id).ShouldBe([prize.Id]);

        var first = (await ClaimAsync(prize.Id)).Value;
        var again = (await ClaimAsync(prize.Id)).Value;

        first.ClaimedNow.ShouldBeTrue();
        first.BalanceAfter.ShouldBe(Wallet.WelcomeGrant + 2_500);
        again.ShouldBe(first with { ClaimedNow = false });
        _economy.Wallets.Single().Balance.ShouldBe(Wallet.WelcomeGrant + 2_500);
        (await new ListPendingRewardsHandler(_rewards).HandleAsync(_player, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task InboxReward_OfAnotherPlayer_IsNotFound()
    {
        var prize = _rewards.Grant(Guid.CreateVersion7(), 2_500, _clock.GetUtcNow());

        (await ClaimAsync(prize.Id)).Error.ShouldBe(RewardErrors.NotFound);
        (await ClaimAsync(Guid.CreateVersion7())).Error.ShouldBe(RewardErrors.NotFound);
        _economy.Wallets.ShouldBeEmpty();
    }

    [Fact]
    public async Task InboxReward_ClaimedConcurrently_PaysOnce()
    {
        var prize = _rewards.Grant(_player, 2_500, _clock.GetUtcNow());
        _unitOfWork.FailNextCommitWith = new ConcurrencyConflictException("reward changed");
        _unitOfWork.OnDiscard = () => _rewards.ClaimCommitted(prize.Id, _economy, _clock.GetUtcNow());

        var claim = (await ClaimAsync(prize.Id)).Value;

        claim.ClaimedNow.ShouldBeFalse();
        _economy.Ledger.Count(e => e.Reason == LedgerReason.Grant).ShouldBe(1);
        _economy.Ledger.Sum(e => e.Amount).ShouldBe(_economy.Wallets.Single().Balance);
    }

    [Fact]
    public async Task SeasonPrizes_AreGrantedPerSeason_AndSkippedWhenAnotherInstanceWon()
    {
        var store = new FakeSeasonPrizeStore();
        var won = Guid.CreateVersion7();
        var lost = Guid.CreateVersion7();
        store.Awaiting.AddRange([won, lost]);
        store.Results[won] = 4;
        store.Results[lost] = null;
        var handler = new GrantSeasonPrizesHandler(store, _clock, NullLogger<GrantSeasonPrizesHandler>.Instance);

        (await handler.HandleAsync(CancellationToken.None)).ShouldBe(4);

        store.Granted.ShouldBe([won, lost]);
        store.TiersSeen.ShouldBeSameAs(SeasonPrizeTable.Tiers);
    }
}

/// <summary>
/// In-memory reward and streak ports that behave like EF over retries: reads hand out tracked copies of committed
/// rows, and only a commit writes tracked copies and new rows back. A discard forgets them.
/// </summary>
internal sealed class InMemoryRewards : IRewardRepository, IDailyStreakRepository
{
    private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly List<Reward> _trackedRewards = [];
    private readonly List<DailyStreak> _trackedStreaks = [];
    private readonly List<Reward> _newRewards = [];
    private readonly List<DailyStreak> _newStreaks = [];

    public List<Reward> Committed { get; } = [];

    public List<DailyStreak> Streaks { get; } = [];

    public Reward Grant(Guid playerId, long coins, DateTimeOffset now)
    {
        var reward = Reward.Create(playerId, RewardKind.SeasonPrize, $"season:{Guid.CreateVersion7():N}", new Price(Currency.Coins, coins), "Prize", now).Value;
        Committed.Add(reward);
        return reward;
    }

    /// <summary>Plays another request that claimed the reward and committed.</summary>
    public void ClaimCommitted(Guid rewardId, InMemoryEconomy economy, DateTimeOffset now)
    {
        var reward = Committed.Single(r => r.Id == rewardId);
        var wallet = economy.GetOrOpenAsync(reward.PlayerId, reward.Currency, CancellationToken.None).Result;
        economy.AddLedgerEntry(reward.Claim(wallet, now).Value);
        economy.Commit();
    }

    public Task<Reward?> GetAsync(Guid playerId, Guid rewardId, CancellationToken cancellationToken) =>
        Task.FromResult(Track(Committed.SingleOrDefault(r => r.Id == rewardId && r.PlayerId == playerId)));

    /// <summary>Runs once after the next source lookup: lets a test commit a "concurrent" claim right after it.</summary>
    public Action? AfterNextSourceLookup { get; set; }

    public Task<Reward?> GetBySourceAsync(Guid playerId, string sourceKey, CancellationToken cancellationToken)
    {
        var reward = Track(Committed.SingleOrDefault(r => r.PlayerId == playerId && r.SourceKey == sourceKey));
        var after = AfterNextSourceLookup;
        AfterNextSourceLookup = null;
        after?.Invoke();
        return Task.FromResult(reward);
    }

    public Task<IReadOnlyList<Reward>> GetPendingAsync(Guid playerId, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Reward>>(Committed.Where(r => r.PlayerId == playerId && !r.IsClaimed).Take(limit).ToList());

    public void Add(Reward reward) => _newRewards.Add(reward);

    public Task<DailyStreak?> GetAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var committed = Streaks.SingleOrDefault(s => s.PlayerId == playerId);
        if (committed is null)
        {
            return Task.FromResult<DailyStreak?>(null);
        }

        var copy = (DailyStreak)Clone.Invoke(committed, null)!;
        _trackedStreaks.Add(copy);
        return Task.FromResult<DailyStreak?>(copy);
    }

    public void Add(DailyStreak streak) => _newStreaks.Add(streak);

    public void Commit()
    {
        foreach (var reward in _trackedRewards)
        {
            Committed[Committed.FindIndex(r => r.Id == reward.Id)] = reward;
        }

        foreach (var streak in _trackedStreaks)
        {
            Streaks[Streaks.FindIndex(s => s.PlayerId == streak.PlayerId)] = streak;
        }

        Committed.AddRange(_newRewards);
        Streaks.AddRange(_newStreaks);
        Discard();
    }

    public void Discard()
    {
        _trackedRewards.Clear();
        _trackedStreaks.Clear();
        _newRewards.Clear();
        _newStreaks.Clear();
    }

    private Reward? Track(Reward? committed)
    {
        if (committed is null)
        {
            return null;
        }

        var copy = (Reward)Clone.Invoke(committed, null)!;
        _trackedRewards.Add(copy);
        return copy;
    }
}

internal sealed class RewardsUnitOfWork(InMemoryEconomy economy, InMemoryRewards rewards) : IUnitOfWork
{
    public int Commits { get; private set; }

    public int Discards { get; private set; }

    public Exception? FailNextCommitWith { get; set; }

    /// <summary>Runs after a discard: lets a test commit a "concurrent" request in between attempts.</summary>
    public Action? OnDiscard { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (FailNextCommitWith is { } exception)
        {
            FailNextCommitWith = null;
            throw exception;
        }

        economy.Commit();
        rewards.Commit();
        Commits++;
        return Task.CompletedTask;
    }

    public void DiscardChanges()
    {
        Discards++;
        economy.Discard();
        rewards.Discard();
        OnDiscard?.Invoke();
        OnDiscard = null;
    }
}

internal sealed class FakeSeasonPrizeStore : ISeasonPrizeStore
{
    public List<Guid> Awaiting { get; } = [];

    public Dictionary<Guid, int?> Results { get; } = [];

    public List<Guid> Granted { get; } = [];

    public IReadOnlyList<PrizeTier>? TiersSeen { get; private set; }

    public Task<IReadOnlyList<Guid>> GetSeasonsAwaitingPrizesAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Awaiting.Take(limit).ToList());

    public Task<int?> GrantAsync(Guid seasonId, IReadOnlyList<PrizeTier> tiers, Currency currency, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Granted.Add(seasonId);
        TiersSeen = tiers;
        return Task.FromResult(Results[seasonId]);
    }
}
