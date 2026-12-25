using Liveforge.Domain.Common;

namespace Liveforge.Domain.Matchmaking;

public static class MatchmakingErrors
{
    public static readonly Error NotQueued =
        Error.NotFound("matchmaking.not_queued", "You are not looking for an opponent.");

    public static readonly Error AlreadyQueued =
        Error.Conflict("matchmaking.already_queued", "You are already looking for an opponent in another mode. Cancel that search first.");

    public static readonly Error AlreadyMatched =
        Error.Conflict("matchmaking.already_matched", "An opponent was already found. Start the duel.");

    public static readonly Error Unavailable =
        Error.Unavailable("matchmaking.unavailable", "Matchmaking is temporarily unavailable. Try again shortly.");
}

public static class DuelErrors
{
    public static readonly Error NotFound =
        Error.NotFound("duels.not_found", "The duel does not exist.");

    public static readonly Error AlreadyPlayed =
        Error.Conflict("duels.already_played", "You already used your attempt in this duel.");

    public static readonly Error StartExpired =
        Error.Conflict("duels.start_expired", "The time to start this duel has passed.");

    public static readonly Error Forfeited =
        Error.Conflict("duels.forfeited", "You gave up this duel.");

    public static readonly Error NothingToForfeit =
        Error.Conflict("duels.nothing_to_forfeit", "Your part in this duel is already over.");
}
