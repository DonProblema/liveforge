using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;

namespace Liveforge.Application.Rewards;

public sealed record RewardView(
    Guid Id, RewardKind Kind, string Description, Currency Currency, long Amount, DateTimeOffset CreatedAt, DateTimeOffset? ClaimedAt)
{
    public static RewardView From(Reward reward) =>
        new(reward.Id, reward.Kind, reward.Description, reward.Currency, reward.Amount, reward.CreatedAt, reward.ClaimedAt);
}

/// <param name="ClaimedNow">False when the reward had already been claimed: nothing was paid by this request.</param>
public sealed record RewardClaim(
    Guid RewardId, RewardKind Kind, Currency Currency, long Amount, long BalanceAfter, DateTimeOffset ClaimedAt, bool ClaimedNow)
{
    public static RewardClaim From(Reward reward, bool claimedNow) => new(
        reward.Id,
        reward.Kind,
        reward.Currency,
        reward.Amount,
        reward.BalanceAfter ?? throw new InvalidOperationException($"Reward {reward.Id} is not claimed."),
        reward.ClaimedAt ?? throw new InvalidOperationException($"Reward {reward.Id} is not claimed."),
        claimedNow);
}

/// <param name="StreakDay">The streak day this claim counted as (1 = first day).</param>
/// <param name="NextClaimAt">When the next daily reward can be claimed: the next UTC midnight.</param>
public sealed record DailyClaim(int StreakDay, RewardClaim Reward, DateTimeOffset NextClaimAt);

/// <param name="CurrentStreak">Streak including today if claimed, or as it stands for a claim today (0 if broken).</param>
/// <param name="NextStreakDay">The streak day the next claim will count as.</param>
/// <param name="Schedule">Coins per day of the weekly cycle.</param>
public sealed record DailyRewardStatus(
    int CurrentStreak,
    int LongestStreak,
    bool ClaimedToday,
    int NextStreakDay,
    long NextAmount,
    DateTimeOffset NextClaimAt,
    IReadOnlyList<long> Schedule);
