using System.Diagnostics.Metrics;

namespace Liveforge.Application.Leaderboards;

/// <summary>Business metrics, exported through OpenTelemetry (meter name <c>Liveforge</c>).</summary>
public static class LeaderboardMetrics
{
    public const string MeterName = "Liveforge";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> ScoresRecorded = Meter.CreateCounter<long>(
        "liveforge.leaderboard.scores_recorded", description: "Scores recorded, tagged by whether they were a personal best.");

    private static readonly Counter<long> RankingStoreFailures = Meter.CreateCounter<long>(
        "liveforge.leaderboard.ranking_store_failures", description: "Redis ranking operations that failed (reads fell back to Postgres).");

    private static readonly Counter<long> SeasonsClosed = Meter.CreateCounter<long>(
        "liveforge.leaderboard.seasons_closed", description: "Seasons closed by the rollover job.");

    public static void ScoreRecorded(string leaderboard, bool personalBest) =>
        ScoresRecorded.Add(1, new("leaderboard", leaderboard), new("personal_best", personalBest));

    public static void RankingStoreFailed(string operation) =>
        RankingStoreFailures.Add(1, new KeyValuePair<string, object?>("operation", operation));

    public static void SeasonClosed(string leaderboard) =>
        SeasonsClosed.Add(1, new KeyValuePair<string, object?>("leaderboard", leaderboard));
}
