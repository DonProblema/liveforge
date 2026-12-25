using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;

namespace Liveforge.Application.Abstractions.Persistence;

public interface IDuelRepository
{
    /// <summary>Tracked for update, with its players.</summary>
    Task<Duel?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The duel this player was paired for and can still start, if any.</summary>
    Task<Duel?> GetAwaitingStartAsync(Guid playerId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Open duels that neither player can change any more, oldest first.</summary>
    Task<IReadOnlyList<Guid>> GetSettleableAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>Whether any duel is still being played or waiting to be settled.</summary>
    Task<bool> AnyOpenAsync(CancellationToken cancellationToken);

    /// <summary>The match sessions started for a duel.</summary>
    Task<IReadOnlyList<MatchSession>> GetMatchesAsync(Duel duel, CancellationToken cancellationToken);

    void Add(Duel duel);
}

public interface IPlayerRatingRepository
{
    /// <summary>Tracked for update; null until the player's first rated duel in the mode.</summary>
    Task<PlayerRating?> GetAsync(Guid playerId, Guid leaderboardId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlayerRating>> GetAllAsync(Guid playerId, CancellationToken cancellationToken);

    void Add(PlayerRating rating);
}
