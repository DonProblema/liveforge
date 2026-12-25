using System.Diagnostics.Metrics;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Matchmaking;

namespace Liveforge.Application.Matchmaking;

/// <summary>Wait and rating gap are the two sides of matchmaking quality: improving one costs the other. Watch both.</summary>
public static class MatchmakingMetrics
{
    private static readonly Meter Meter = new(LeaderboardMetrics.MeterName);

    private static readonly Histogram<double> Wait = Meter.CreateHistogram<double>(
        "liveforge.matchmaking.wait", unit: "s", description: "Time each paired player spent in the queue, by leaderboard.");

    private static readonly Histogram<int> Gap = Meter.CreateHistogram<int>(
        "liveforge.matchmaking.rating_gap", description: "Rating difference between paired players, by leaderboard.");

    private static readonly Counter<long> Settled = Meter.CreateCounter<long>(
        "liveforge.matchmaking.duels_settled", description: "Duels settled, by leaderboard and outcome.");

    private static readonly Counter<long> Failures = Meter.CreateCounter<long>(
        "liveforge.matchmaking.failures", description: "Matchmaking steps that failed and will be retried, by operation.");

    public static void Paired(string leaderboard, Pair pair, DateTimeOffset now)
    {
        var tag = new KeyValuePair<string, object?>("leaderboard", leaderboard);
        Wait.Record((now - pair.First.QueuedAt).TotalSeconds, tag);
        Wait.Record((now - pair.Second.QueuedAt).TotalSeconds, tag);
        Gap.Record(pair.RatingGap, tag);
    }

    public static void DuelSettled(string leaderboard, Duel duel)
    {
        var outcome = duel.Players[0].Result switch
        {
            DuelResult.NoContest => "no_contest",
            DuelResult.Draw => "draw",
            _ => duel.Players.Any(p => p.Score is null) ? "forfeit" : "decided",
        };
        Settled.Add(1, new("leaderboard", leaderboard), new("outcome", outcome));
    }

    public static void Failure(string operation) => Failures.Add(1, new KeyValuePair<string, object?>("operation", operation));
}
