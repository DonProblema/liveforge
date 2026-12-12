using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Rewards;

/// <summary>
/// Pays today's daily login reward and advances the streak, at most once per player and UTC day. The same layers
/// as a purchase keep it safe:
/// <list type="number">
/// <item><b>Natural idempotency key:</b> the reward's source is <c>daily:{date}</c> and (player, source) is unique,
/// so two copies of the request racing each other create one reward. A repeat returns the first result.</item>
/// <item><b>Optimistic concurrency</b> on the streak and the wallet: the loser of a race re-reads and replays.</item>
/// <item><b>One transaction:</b> streak, reward, wallet credit and ledger entry are committed together.</item>
/// </list>
/// </summary>
public sealed partial class ClaimDailyRewardHandler(
    IRewardRepository rewards,
    IDailyStreakRepository streaks,
    IWalletRepository wallets,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ClaimDailyRewardHandler> logger)
{
    public const int MaxAttempts = 3;

    public async Task<Result<DailyClaim>> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var now = RewardClock.Now(timeProvider);
            var today = RewardClock.Day(now);

            var existing = await rewards.GetBySourceAsync(playerId, Reward.DailySourceKey(today), cancellationToken);
            if (existing is { IsClaimed: true })
            {
                return Replay(existing, await streaks.GetAsync(playerId, cancellationToken), today);
            }

            try
            {
                return await TryClaimAsync(playerId, today, now, cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                RewardMetrics.Conflict();
            }
            catch (UniqueConstraintViolationException exception)
            {
                // The same claim won a race (the next attempt replays it), or the first streak row was created
                // concurrently (the next attempt reads it).
                LogUniqueConflict(logger, playerId, exception.ConstraintName);
                RewardMetrics.Conflict();
            }

            unitOfWork.DiscardChanges();
        }

        RewardMetrics.Claim(RewardKind.DailyLogin, RewardErrors.ConcurrentUpdate.Code);
        return RewardErrors.ConcurrentUpdate;
    }

    private async Task<Result<DailyClaim>> TryClaimAsync(Guid playerId, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var streak = await streaks.GetAsync(playerId, cancellationToken);
        var isNewStreak = streak is null;
        streak ??= DailyStreak.Start(playerId);

        if (streak.HasClaimedOn(today))
        {
            // A concurrent claim committed between the reward lookup above and this read: the reward and the streak
            // are committed together, so the reward is there now. Answer with it instead of a conflict.
            var winner = await rewards.GetBySourceAsync(playerId, Reward.DailySourceKey(today), cancellationToken);
            if (winner is { IsClaimed: true })
            {
                return Replay(winner, streak, today);
            }
        }

        var day = streak.Claim(today, now);
        if (!day.IsSuccess)
        {
            return Fail(day.Error);
        }

        var prize = DailyRewardSchedule.ForDay(day.Value);
        var wallet = await wallets.GetOrOpenAsync(playerId, prize.Currency, cancellationToken);
        var reward = Reward.Create(
            playerId, RewardKind.DailyLogin, Reward.DailySourceKey(today), prize, $"Daily login reward, day {day.Value}", now);
        if (!reward.IsSuccess)
        {
            return Fail(reward.Error);
        }

        var credit = reward.Value.Claim(wallet, now);
        if (!credit.IsSuccess)
        {
            return Fail(credit.Error);
        }

        rewards.Add(reward.Value);
        wallets.AddLedgerEntry(credit.Value);
        if (isNewStreak)
        {
            streaks.Add(streak);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        RewardMetrics.Claim(RewardKind.DailyLogin, "claimed");
        RewardMetrics.Granted(RewardKind.DailyLogin, prize.Amount);
        return new DailyClaim(day.Value, RewardClaim.From(reward.Value, claimedNow: true), RewardClock.NextDay(today));
    }

    private static DailyClaim Replay(Reward reward, DailyStreak? streak, DateOnly today)
    {
        RewardMetrics.Claim(RewardKind.DailyLogin, "replayed");
        return new DailyClaim(streak?.Current ?? 1, RewardClaim.From(reward, claimedNow: false), RewardClock.NextDay(today));
    }

    private static Error Fail(Error error)
    {
        RewardMetrics.Claim(RewardKind.DailyLogin, error.Code);
        return error;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily claim by {PlayerId} hit unique constraint {Constraint}; retrying")]
    private static partial void LogUniqueConflict(ILogger logger, Guid playerId, string? constraint);
}

public sealed class GetDailyRewardStatusHandler(IDailyStreakRepository streaks, TimeProvider timeProvider)
{
    public async Task<DailyRewardStatus> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var today = RewardClock.Day(timeProvider.GetUtcNow());
        var streak = await streaks.GetAsync(playerId, cancellationToken) ?? DailyStreak.Start(playerId);

        var claimedToday = streak.HasClaimedOn(today);
        var nextDay = claimedToday ? streak.DayIfClaimedOn(today.AddDays(1)) : streak.DayIfClaimedOn(today);

        // A streak that missed yesterday is already broken, even though the stored row still says otherwise.
        var current = claimedToday ? streak.Current : nextDay - 1;

        return new DailyRewardStatus(
            current,
            streak.Longest,
            claimedToday,
            nextDay,
            DailyRewardSchedule.ForDay(nextDay).Amount,
            claimedToday ? RewardClock.NextDay(today) : RewardClock.StartOf(today),
            DailyRewardSchedule.WeeklyCoins);
    }
}

/// <summary>Reward days are UTC calendar days. Timestamps are truncated to what Postgres stores, so replays match.</summary>
internal static class RewardClock
{
    public static DateTimeOffset Now(TimeProvider timeProvider)
    {
        var value = timeProvider.GetUtcNow();
        return new DateTimeOffset(value.Ticks - (value.Ticks % 10), TimeSpan.Zero);
    }

    public static DateOnly Day(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime);

    public static DateTimeOffset StartOf(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    public static DateTimeOffset NextDay(DateOnly day) => StartOf(day.AddDays(1));
}
