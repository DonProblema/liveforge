namespace Liveforge.Domain.Leaderboards;

/// <summary>
/// Packs a score and the time it was achieved into one number that orders correctly, so a Redis sorted set
/// ranks equal scores by "who got there first" instead of by player id.
/// <code>
/// HigherIsBetter: encoded = score · 2^22 + (2^22 − 1 − secondsSinceSeasonStart)   → sort descending
/// LowerIsBetter:  encoded = score · 2^22 + secondsSinceSeasonStart               → sort ascending
/// </code>
/// 2^22 seconds ≈ 48.5 days covers the longest (monthly) season, and scores are capped at 2^31 − 1, so the result
/// stays below 2^53 and is represented exactly by the IEEE-754 double Redis uses for sorted-set scores.
/// </summary>
public static class RankingScore
{
    public const long MaxScore = int.MaxValue;

    private const int TieBreakBits = 22;
    private const long TieBreakRange = 1L << TieBreakBits;

    public static bool IsValid(long score) => score is >= 0 and <= MaxScore;

    public static double Encode(SortOrder sortOrder, long score, DateTimeOffset achievedAt, DateTimeOffset seasonStart)
    {
        if (!IsValid(score))
        {
            throw new ArgumentOutOfRangeException(nameof(score), score, $"Scores must be between 0 and {MaxScore}.");
        }

        var seconds = Math.Clamp((long)(achievedAt - seasonStart).TotalSeconds, 0, TieBreakRange - 1);
        var tieBreak = sortOrder == SortOrder.HigherIsBetter ? TieBreakRange - 1 - seconds : seconds;

        return (score * TieBreakRange) + tieBreak;
    }

    public static long Decode(double encoded) => (long)encoded >> TieBreakBits;
}
