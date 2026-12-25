using Liveforge.Domain.Matchmaking;

namespace Liveforge.Application.Abstractions.Matchmaking;

/// <param name="DuelId">Set once an opponent was found: the player left the queue for this duel.</param>
public sealed record QueueTicket(Guid TicketId, Guid PlayerId, Guid LeaderboardId, int Rating, DateTimeOffset QueuedAt, Guid? DuelId = null);

/// <param name="Removed">True if the player was waiting and no longer is.</param>
/// <param name="DuelId">Set if it was too late: they were already paired for this duel.</param>
public sealed record CancelOutcome(bool Removed, Guid? DuelId);

/// <summary>
/// Players looking for an opponent, shared by every API instance: at most one ticket per player, whatever the mode or
/// the device. A ticket is a lease that the player's client keeps renewing, so one that crashes or loses its
/// connection drops out by itself. Every operation is atomic. Methods throw
/// <see cref="MatchmakingStoreUnavailableException"/> if the store cannot be reached.
/// </summary>
public interface IMatchmakingStore
{
    /// <summary>Adds the ticket, unless the player already has one, which is then renewed and returned instead.</summary>
    Task<QueueTicket> EnqueueAsync(QueueTicket ticket, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>The player's ticket, renewed if they are still waiting; null if they have none.</summary>
    Task<QueueTicket?> RenewAsync(Guid playerId, TimeSpan lease, CancellationToken cancellationToken);

    Task<CancelOutcome> CancelAsync(Guid playerId, CancellationToken cancellationToken);

    /// <summary>At most one caller per <paramref name="interval"/> gets true, so instances do not repeat each other's work.</summary>
    Task<bool> TryBeginTickAsync(TimeSpan interval, CancellationToken cancellationToken);

    /// <summary>The modes somebody may be waiting in.</summary>
    Task<IReadOnlyList<Guid>> GetModesAsync(CancellationToken cancellationToken);

    /// <summary>Who is waiting in a mode, longest wait first. Also forgets the players whose lease ran out.</summary>
    Task<IReadOnlyList<WaitingPlayer>> GetWaitingAsync(Guid leaderboardId, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Takes both players out of the queue for a duel, if both are still waiting with these same tickets; otherwise
    /// changes nothing. The claim lapses after <paramref name="holdFor"/> unless it is confirmed.
    /// </summary>
    Task<bool> TryClaimAsync(Guid leaderboardId, Pair pair, Guid duelId, TimeSpan holdFor, CancellationToken cancellationToken);

    /// <summary>The duel is saved: keep pointing both players to it until its start deadline.</summary>
    Task ConfirmAsync(Pair pair, Guid duelId, TimeSpan keepFor, CancellationToken cancellationToken);

    /// <summary>The duel could not be saved: both go back to the queue, keeping the time they have waited.</summary>
    Task ReturnAsync(Guid leaderboardId, Pair pair, Guid duelId, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>Forgets that the player was paired for this duel, so they can search again.</summary>
    Task ForgetDuelAsync(Guid playerId, Guid duelId, CancellationToken cancellationToken);
}

/// <summary>Redis could not be reached, so nobody can queue for now. Duels already created are unaffected.</summary>
public sealed class MatchmakingStoreUnavailableException : Exception
{
    public MatchmakingStoreUnavailableException() { }

    public MatchmakingStoreUnavailableException(string message) : base(message) { }

    public MatchmakingStoreUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
