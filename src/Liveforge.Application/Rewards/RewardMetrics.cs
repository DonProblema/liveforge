using System.Diagnostics.Metrics;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Rewards;

namespace Liveforge.Application.Rewards;

public static class RewardMetrics
{
    private static readonly Meter Meter = new(LeaderboardMetrics.MeterName);

    private static readonly Counter<long> Claims = Meter.CreateCounter<long>(
        "liveforge.rewards.claims", description: "Reward claims, by kind and outcome (claimed, replayed or an error code).");

    private static readonly Counter<long> CurrencyGranted = Meter.CreateCounter<long>(
        "liveforge.rewards.currency_granted", description: "Soft currency paid out by rewards, by kind.");

    private static readonly Counter<long> SeasonPrizes = Meter.CreateCounter<long>(
        "liveforge.rewards.season_prizes", description: "End-of-season prizes put in player inboxes.");

    private static readonly Counter<long> ClaimConflicts = Meter.CreateCounter<long>(
        "liveforge.rewards.claim_conflicts", description: "Claim attempts retried after a concurrent change.");

    public static void Claim(RewardKind kind, string outcome) =>
        Claims.Add(1, new("kind", kind.ToString()), new("outcome", outcome));

    public static void Granted(RewardKind kind, long amount) =>
        CurrencyGranted.Add(amount, new KeyValuePair<string, object?>("kind", kind.ToString()));

    public static void PrizesGranted(int count) => SeasonPrizes.Add(count);

    public static void Conflict() => ClaimConflicts.Add(1);
}
