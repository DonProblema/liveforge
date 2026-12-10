using Liveforge.Domain.Common;
using Liveforge.Domain.Matches;

namespace Liveforge.Domain.Leaderboards;

/// <summary>
/// Plausibility limits for one game mode. They are checked against the match duration measured by the server
/// (from match start to submission), never against a duration reported by the client.
/// </summary>
/// <remarks>
/// These checks reject impossible results; they cannot prove a result is legitimate. A modified client that plays
/// within the limits is not detected here (see ADR-0007).
/// </remarks>
public sealed record ScoreRules
{
    /// <summary>Generous limits for boards that have not been tuned yet.</summary>
    public static readonly ScoreRules Default = new()
    {
        MinScore = 0,
        MaxScore = RankingScore.MaxScore,
        MaxScorePerSecond = null,
        ScoreIsRunTimeMilliseconds = false,
        MinMatchDuration = TimeSpan.FromSeconds(5),
        MaxMatchDuration = TimeSpan.FromHours(1),
    };

    /// <summary>Network jitter allowed when a run time is compared with the server-measured duration.</summary>
    public static readonly TimeSpan RunTimeTolerance = TimeSpan.FromSeconds(1);

    private ScoreRules()
    {
    }

    public long MinScore { get; private init; }

    public long MaxScore { get; private init; }

    /// <summary>Highest scoring rate a player can sustain. Null when the mode has no meaningful rate.</summary>
    public double? MaxScorePerSecond { get; private init; }

    /// <summary>
    /// True for time-based modes where the score is the run time in milliseconds (lower is better). A run cannot
    /// take longer than the match the server saw, so the score must fit in the server-measured duration.
    /// </summary>
    public bool ScoreIsRunTimeMilliseconds { get; private init; }

    /// <summary>Shorter matches are rejected: nobody finishes a real match this fast.</summary>
    public TimeSpan MinMatchDuration { get; private init; }

    /// <summary>A match must be submitted within this time, after which it expires.</summary>
    public TimeSpan MaxMatchDuration { get; private init; }

    public static Result<ScoreRules> Create(
        long minScore,
        long maxScore,
        double? maxScorePerSecond,
        bool scoreIsRunTimeMilliseconds,
        TimeSpan minMatchDuration,
        TimeSpan maxMatchDuration)
    {
        var valid = minScore >= 0
            && maxScore >= minScore
            && RankingScore.IsValid(maxScore)
            && maxScorePerSecond is null or > 0
            && minMatchDuration >= TimeSpan.Zero
            && maxMatchDuration > minMatchDuration
            && maxMatchDuration <= TimeSpan.FromDays(1);

        if (!valid)
        {
            return LeaderboardErrors.InvalidScoreRules;
        }

        return new ScoreRules
        {
            MinScore = minScore,
            MaxScore = maxScore,
            MaxScorePerSecond = maxScorePerSecond,
            ScoreIsRunTimeMilliseconds = scoreIsRunTimeMilliseconds,
            MinMatchDuration = minMatchDuration,
            MaxMatchDuration = maxMatchDuration,
        };
    }

    /// <summary>Checks a score against the match duration measured by the server.</summary>
    /// <returns>Success, or the first rule the score breaks.</returns>
    public Result Check(long score, TimeSpan matchDuration)
    {
        if (matchDuration < MinMatchDuration)
        {
            return MatchErrors.MatchTooShort;
        }

        if (score < MinScore || score > MaxScore)
        {
            return MatchErrors.ScoreOutOfRange;
        }

        if (MaxScorePerSecond is { } rate && score > rate * matchDuration.TotalSeconds)
        {
            return MatchErrors.ScoreRateTooHigh;
        }

        if (ScoreIsRunTimeMilliseconds && score > (matchDuration + RunTimeTolerance).TotalMilliseconds)
        {
            return MatchErrors.RunTimeExceedsMatch;
        }

        return Result.Success();
    }
}
