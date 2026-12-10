using Liveforge.Domain.Common;

namespace Liveforge.Domain.Leaderboards;

public static class LeaderboardErrors
{
    public static readonly Error InvalidKey =
        Error.Validation(
            "leaderboards.invalid_key",
            $"Leaderboard keys must be {LeaderboardKey.MinLength}-{LeaderboardKey.MaxLength} lowercase letters, digits or single dashes.");

    public static readonly Error InvalidName =
        Error.Validation("leaderboards.invalid_name", $"Leaderboard names must be 1-{Leaderboard.MaxNameLength} characters.");

    public static readonly Error InvalidScore =
        Error.Validation("leaderboards.invalid_score", $"Scores must be between 0 and {RankingScore.MaxScore}.");

    public static readonly Error InvalidScoreRules =
        Error.Validation("leaderboards.invalid_score_rules", "The score rules are inconsistent (check ranges and durations).");

    public static readonly Error NotFound =
        Error.NotFound("leaderboards.not_found", "The leaderboard does not exist.");

    public static readonly Error KeyTaken =
        Error.Conflict("leaderboards.key_taken", "A leaderboard with this key already exists.");

    public static readonly Error SeasonNotFound =
        Error.NotFound("leaderboards.season_not_found", "The season does not exist.");

    public static readonly Error SeasonClosed =
        Error.Conflict("leaderboards.season_closed", "The season this score belongs to has already closed.");

    public static readonly Error PlayerNotRanked =
        Error.NotFound("leaderboards.player_not_ranked", "The player has no score in this season.");
}
