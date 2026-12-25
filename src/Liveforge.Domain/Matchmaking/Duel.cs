using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;

namespace Liveforge.Domain.Matchmaking;

public enum DuelStatus
{
    /// <summary>Waiting for both players to play, or to run out of time.</summary>
    Open,
    Settled,
}

/// <summary>
/// Two players of similar level, one game mode, one attempt each: the better score wins. Each attempt is an ordinary
/// signed <see cref="MatchSession"/>, so a duel is exactly as hard to cheat as the leaderboard, and no client ever
/// reports who won.
/// </summary>
public sealed class Duel
{
    /// <summary>
    /// How long after a deadline a duel may be settled. A request accepted at the last instant may still be on its
    /// way to the database; this keeps it from losing to the settlement.
    /// </summary>
    public static readonly TimeSpan SettlementGrace = TimeSpan.FromSeconds(5);

    private readonly List<DuelPlayer> _players = [];

    private Duel(Guid id, Guid leaderboardId, DateTimeOffset createdAt, DateTimeOffset startBy)
    {
        Id = id;
        LeaderboardId = leaderboardId;
        CreatedAt = createdAt;
        StartBy = startBy;
        Status = DuelStatus.Open;
    }

    // Required by EF Core for materialisation.
    private Duel()
    {
    }

    public Guid Id { get; private set; }

    public Guid LeaderboardId { get; private set; }

    public DuelStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>A player who has not started by then is a no-show.</summary>
    public DateTimeOffset StartBy { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public IReadOnlyList<DuelPlayer> Players => _players;

    public static Duel Create(Guid id, Guid leaderboardId, WaitingPlayer first, WaitingPlayer second, DateTimeOffset now, TimeSpan startWithin)
    {
        if (first.PlayerId == second.PlayerId)
        {
            throw new ArgumentException("A player cannot duel themselves.", nameof(second));
        }

        var duel = new Duel(id, leaderboardId, now, now + startWithin);
        duel._players.Add(new DuelPlayer(id, first.PlayerId, first.Rating));
        duel._players.Add(new DuelPlayer(id, second.PlayerId, second.Rating));
        return duel;
    }

    public DuelPlayer? Find(Guid playerId) => _players.Find(p => p.PlayerId == playerId);

    public DuelPlayer OpponentOf(Guid playerId) => _players.Single(p => p.PlayerId != playerId);

    /// <summary>Whether the player still has to start, and still can.</summary>
    public bool AwaitsStartBy(Guid playerId, DateTimeOffset now) =>
        Status == DuelStatus.Open && now <= StartBy && Find(playerId) is { MatchId: null, HasForfeited: false };

    /// <summary>Links the player's one attempt to the duel.</summary>
    public Result Start(Guid playerId, Guid matchId, DateTimeOffset now)
    {
        var player = Find(playerId);
        if (player is null)
        {
            return DuelErrors.NotFound;
        }

        if (player.HasForfeited)
        {
            return DuelErrors.Forfeited;
        }

        if (player.MatchId is not null)
        {
            return DuelErrors.AlreadyPlayed;
        }

        if (!AwaitsStartBy(playerId, now))
        {
            return DuelErrors.StartExpired;
        }

        player.MatchId = matchId;
        return Result.Success();
    }

    /// <summary>
    /// Gives up: the player will not post a score, so the opponent need not wait for one. Allowed until their part is
    /// over, started or not. Giving up twice is fine.
    /// </summary>
    /// <param name="match">The player's match session, if they started.</param>
    public Result Forfeit(Guid playerId, MatchSession? match, DateTimeOffset now)
    {
        var player = Find(playerId);
        if (player is null)
        {
            return DuelErrors.NotFound;
        }

        if (player.HasForfeited)
        {
            return Result.Success();
        }

        // A posted score stands, and a duel that was settled or ran out of time has its result already.
        if (Status != DuelStatus.Open || match is not null && match.Status != MatchStatus.Open || IsFinal(player, match, now))
        {
            return DuelErrors.NothingToForfeit;
        }

        player.ForfeitedAt = now;
        return Result.Success();
    }

    /// <summary>
    /// Decides the duel once neither player can change the outcome any more. A player without an accepted score (never
    /// started, abandoned, gave up, or rejected as implausible) loses to one who has it.
    /// </summary>
    /// <param name="matches">The match sessions the players started for this duel.</param>
    /// <returns>False, changing nothing, while somebody can still post a score.</returns>
    public bool TrySettle(Leaderboard leaderboard, IReadOnlyCollection<MatchSession> matches, DateTimeOffset now)
    {
        if (Status != DuelStatus.Open || !_players.TrueForAll(p => IsFinal(p, MatchOf(p), now)))
        {
            return false;
        }

        foreach (var player in _players)
        {
            // Whoever gave up has no score, even if a result of theirs arrived at the same moment.
            player.Score = !player.HasForfeited && MatchOf(player) is { Status: MatchStatus.Submitted } match ? match.Score : null;
        }

        var (first, second) = (_players[0], _players[1]);
        (first.Result, second.Result) = (first.Score, second.Score) switch
        {
            (null, null) => (DuelResult.NoContest, DuelResult.NoContest),
            (not null, null) => (DuelResult.Win, DuelResult.Loss),
            (null, not null) => (DuelResult.Loss, DuelResult.Win),
            ({ } a, { } b) when a == b => (DuelResult.Draw, DuelResult.Draw),
            ({ } a, { } b) when leaderboard.IsImprovement(a, b) => (DuelResult.Win, DuelResult.Loss),
            _ => (DuelResult.Loss, DuelResult.Win),
        };

        Status = DuelStatus.Settled;
        SettledAt = now;
        return true;

        MatchSession? MatchOf(DuelPlayer player) => matches.SingleOrDefault(m => m.Id == player.MatchId);
    }

    /// <summary>Moves one of the two players' rating by the result. A duel without a contest moves nothing.</summary>
    public void ApplyTo(PlayerRating rating, DateTimeOffset now)
    {
        if (Find(rating.PlayerId) is not { Result: { } result } player)
        {
            throw new InvalidOperationException("Only a settled duel can move its players' ratings.");
        }

        if (result != DuelResult.NoContest)
        {
            player.RatingChange = rating.Record(result, player.Rating, OpponentOf(player.PlayerId).Rating, now);
        }
    }

    private bool IsFinal(DuelPlayer player, MatchSession? match, DateTimeOffset now) =>
        player.HasForfeited
        || (player.MatchId is null
            ? now > StartBy + SettlementGrace
            : match is null || match.Status != MatchStatus.Open || now > match.ExpiresAt + SettlementGrace);
}

/// <summary>One side of a <see cref="Duel"/>.</summary>
public sealed class DuelPlayer
{
    internal DuelPlayer(Guid duelId, Guid playerId, int rating)
    {
        DuelId = duelId;
        PlayerId = playerId;
        Rating = rating;
    }

    // Required by EF Core for materialisation.
    private DuelPlayer()
    {
    }

    public Guid DuelId { get; private set; }

    public Guid PlayerId { get; private set; }

    /// <summary>The player's rating when they were paired.</summary>
    public int Rating { get; private set; }

    /// <summary>The player's attempt, once started.</summary>
    public Guid? MatchId { get; internal set; }

    /// <summary>When the player gave up, if they did.</summary>
    public DateTimeOffset? ForfeitedAt { get; internal set; }

    public bool HasForfeited => ForfeitedAt is not null;

    /// <summary>The accepted score, set when the duel is settled; null if there was none.</summary>
    public long? Score { get; internal set; }

    public DuelResult? Result { get; internal set; }

    public int? RatingChange { get; internal set; }
}
