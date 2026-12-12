using Liveforge.Domain.Economy;

namespace Liveforge.Domain.Rewards;

/// <summary>
/// Daily login reward per streak day, in a weekly cycle that ends with a bigger seventh day, then starts over.
/// Fixed in code for now; tuning it without a deploy is a job for the admin panel.
/// </summary>
public static class DailyRewardSchedule
{
    public static readonly IReadOnlyList<long> WeeklyCoins = [50, 75, 100, 150, 200, 250, 500];

    public static Price ForDay(int streakDay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(streakDay, 1);
        return new Price(Currency.Coins, WeeklyCoins[(streakDay - 1) % WeeklyCoins.Count]);
    }
}

/// <param name="FromRank">First final rank of the tier, inclusive.</param>
/// <param name="ToRank">Last final rank of the tier, inclusive.</param>
public sealed record PrizeTier(int FromRank, int ToRank, long Coins);

/// <summary>
/// End-of-season prizes by final rank, the same for every leaderboard for now. Ties do not exist in final ranks
/// (first to reach a score ranks higher), so every rank pays exactly one player.
/// </summary>
public static class SeasonPrizeTable
{
    public static readonly IReadOnlyList<PrizeTier> Tiers =
    [
        new(1, 1, 5_000),
        new(2, 3, 2_500),
        new(4, 10, 1_000),
        new(11, 100, 250),
    ];

    public static Price? ForRank(int finalRank) =>
        Tiers.FirstOrDefault(t => finalRank >= t.FromRank && finalRank <= t.ToRank) is { } tier
            ? new Price(Currency.Coins, tier.Coins)
            : null;
}
