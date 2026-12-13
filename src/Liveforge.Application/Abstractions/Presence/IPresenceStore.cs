namespace Liveforge.Application.Abstractions.Presence;

/// <summary>
/// Who is online, shared by every API instance. A player is online while at least one instance holds a live
/// connection of theirs and keeps renewing it. Entries expire on their own, so an instance that crashes cannot leave
/// its players online for good.
/// </summary>
public interface IPresenceStore
{
    /// <summary>Marks the players online on <paramref name="instanceId"/> until <paramref name="expiresAt"/>.</summary>
    /// <returns>The players that were offline before this call (they just came online).</returns>
    Task<IReadOnlyList<Guid>> TouchAsync(
        string instanceId, IReadOnlyCollection<Guid> playerIds, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>The player has no connection left on <paramref name="instanceId"/>.</summary>
    /// <returns>True if no other instance holds the player either: they just went offline.</returns>
    Task<bool> LeaveAsync(string instanceId, Guid playerId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<long> CountOnlineAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Up to <paramref name="limit"/> online players, most recently renewed first.</summary>
    Task<IReadOnlyList<Guid>> GetOnlineAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>Which of <paramref name="playerIds"/> are online.</summary>
    Task<IReadOnlySet<Guid>> FilterOnlineAsync(IReadOnlyCollection<Guid> playerIds, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Housekeeping, called by every instance on a timer: removes players whose entries expired (their instance died)
    /// and, for at most one caller per <paramref name="interval"/>, reports the online count if anyone came or went
    /// since the last report. That caller broadcasts it, so clients get one update per interval, not one per instance.
    /// </summary>
    /// <returns>The online count to broadcast, or null if this caller should not broadcast.</returns>
    Task<long?> SweepAsync(DateTimeOffset now, TimeSpan interval, CancellationToken cancellationToken);
}

/// <summary>Redis could not be reached. Presence is best effort: callers log it and carry on.</summary>
public sealed class PresenceStoreUnavailableException : Exception
{
    public PresenceStoreUnavailableException() { }

    public PresenceStoreUnavailableException(string message) : base(message) { }

    public PresenceStoreUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
