using System.Diagnostics.Metrics;
using Liveforge.Application.Leaderboards;

namespace Liveforge.Application.Matches;

/// <summary>Anti-cheat signals: a jump in rejections for one reason or one mode is worth a look.</summary>
public static class MatchMetrics
{
    private static readonly Meter Meter = new(LeaderboardMetrics.MeterName);

    private static readonly Counter<long> MatchesStarted = Meter.CreateCounter<long>(
        "liveforge.matches.started", description: "Matches started, by leaderboard.");

    private static readonly Counter<long> SubmissionsRejected = Meter.CreateCounter<long>(
        "liveforge.matches.submissions_rejected", description: "Score submissions refused, by leaderboard and reason.");

    public static void Started(string leaderboard) =>
        MatchesStarted.Add(1, new KeyValuePair<string, object?>("leaderboard", leaderboard));

    public static void Rejected(string leaderboard, string reason) =>
        SubmissionsRejected.Add(1, new("leaderboard", leaderboard), new("reason", reason));
}
