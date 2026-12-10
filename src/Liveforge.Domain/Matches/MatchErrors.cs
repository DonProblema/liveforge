using Liveforge.Domain.Common;

namespace Liveforge.Domain.Matches;

public static class MatchErrors
{
    public static readonly Error NotFound =
        Error.NotFound("matches.not_found", "The match does not exist.");

    public static readonly Error Expired =
        Error.Conflict("matches.expired", "The match expired before a score was submitted. Start a new match.");

    public static readonly Error AlreadySubmitted =
        Error.Conflict("matches.already_submitted", "This match already has a result. Start a new match to submit another score.");

    public static readonly Error InvalidSignature =
        Error.Unprocessable("matches.invalid_signature", "The submission signature does not match this match and score.");

    public static readonly Error MatchTooShort =
        Error.Unprocessable("matches.too_short", "The match ended too quickly to be a real match.");

    public static readonly Error ScoreOutOfRange =
        Error.Unprocessable("matches.score_out_of_range", "The score is outside the range this game mode allows.");

    public static readonly Error ScoreRateTooHigh =
        Error.Unprocessable("matches.score_rate_too_high", "The score is too high for the duration of the match.");

    public static readonly Error RunTimeExceedsMatch =
        Error.Unprocessable("matches.run_time_exceeds_match", "The reported run time is longer than the match itself.");
}
