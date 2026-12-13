using Liveforge.Application.Abstractions.Presence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Liveforge.Application.Presence;

/// <summary>
/// This instance's side of presence: counts each player's live connections here (any hub, any number of tabs or
/// devices) and tells the shared store when a player gets their first connection or loses their last one.
/// <para>
/// Changes for the same player are serialised, so a quick disconnect and reconnect cannot reach Redis out of order
/// and leave a connected player marked offline. Redis failures are logged and swallowed: losing presence must never
/// stop a player from connecting. The heartbeat repairs the state once Redis is back.
/// </para>
/// </summary>
public sealed partial class PresenceTracker(
    IPresenceStore store,
    TimeProvider timeProvider,
    IOptions<PresenceOptions> options,
    ILogger<PresenceTracker> logger)
{
    private const int StripeCount = 64;

    private readonly Dictionary<Guid, int> _connections = [];
    private readonly Lock _connectionsLock = new();
    private readonly SemaphoreSlim[] _stripes = [.. Enumerable.Range(0, StripeCount).Select(_ => new SemaphoreSlim(1, 1))];

    /// <summary>Identifies this instance's entries in the store. New on every start: a restart is a new instance.</summary>
    public string InstanceId { get; } = Guid.NewGuid().ToString("N");

    public int LocalPlayerCount
    {
        get
        {
            lock (_connectionsLock)
            {
                return _connections.Count;
            }
        }
    }

    public async Task ConnectedAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var stripe = Stripe(playerId);
        await stripe.WaitAsync(cancellationToken);
        try
        {
            if (Change(playerId, +1) != 1)
            {
                return; // Another connection of theirs is already here.
            }

            var now = timeProvider.GetUtcNow();
            var cameOnline = await store.TouchAsync(InstanceId, [playerId], now, now + options.Value.Ttl, cancellationToken);
            if (cameOnline.Count > 0)
            {
                PresenceMetrics.CameOnline();
            }
        }
        catch (PresenceStoreUnavailableException exception)
        {
            PresenceMetrics.Failure("connect");
            LogStoreFailed(logger, exception, "connect");
        }
        finally
        {
            stripe.Release();
        }
    }

    public async Task DisconnectedAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var stripe = Stripe(playerId);
        await stripe.WaitAsync(cancellationToken);
        try
        {
            if (Change(playerId, -1) != 0)
            {
                return; // They still have a connection here.
            }

            if (await store.LeaveAsync(InstanceId, playerId, timeProvider.GetUtcNow(), cancellationToken))
            {
                PresenceMetrics.WentOffline();
            }
        }
        catch (PresenceStoreUnavailableException exception)
        {
            // The entry expires on its own after the TTL.
            PresenceMetrics.Failure("disconnect");
            LogStoreFailed(logger, exception, "disconnect");
        }
        finally
        {
            stripe.Release();
        }
    }

    /// <summary>Renews every player held here. Called on a timer; also restores entries lost while Redis was down.</summary>
    public async Task HeartbeatAsync(CancellationToken cancellationToken)
    {
        Guid[] players;
        lock (_connectionsLock)
        {
            players = [.. _connections.Keys];
        }

        if (players.Length == 0)
        {
            return;
        }

        try
        {
            var now = timeProvider.GetUtcNow();
            var cameOnline = await store.TouchAsync(InstanceId, players, now, now + options.Value.Ttl, cancellationToken);
            if (cameOnline.Count > 0)
            {
                PresenceMetrics.CameOnline(cameOnline.Count);
            }
        }
        catch (PresenceStoreUnavailableException exception)
        {
            PresenceMetrics.Failure("heartbeat");
            LogStoreFailed(logger, exception, "heartbeat");
        }
    }

    /// <summary>Takes every player held here offline at once, on graceful shutdown, instead of waiting for the TTL.</summary>
    public async Task LeaveAllAsync(CancellationToken cancellationToken)
    {
        Guid[] players;
        lock (_connectionsLock)
        {
            players = [.. _connections.Keys];
            _connections.Clear();
        }

        var now = timeProvider.GetUtcNow();
        foreach (var playerId in players)
        {
            try
            {
                if (await store.LeaveAsync(InstanceId, playerId, now, cancellationToken))
                {
                    PresenceMetrics.WentOffline();
                }
            }
            catch (PresenceStoreUnavailableException exception)
            {
                PresenceMetrics.Failure("shutdown");
                LogStoreFailed(logger, exception, "shutdown");
                return; // Redis is gone; the rest expire on their own.
            }
        }
    }

    /// <returns>The player's connection count here after the change.</returns>
    private int Change(Guid playerId, int delta)
    {
        lock (_connectionsLock)
        {
            var count = _connections.GetValueOrDefault(playerId) + delta;
            if (count > 0)
            {
                _connections[playerId] = count;
            }
            else
            {
                _connections.Remove(playerId);
            }

            return Math.Max(count, 0);
        }
    }

    private SemaphoreSlim Stripe(Guid playerId) => _stripes[(int)((uint)playerId.GetHashCode() % StripeCount)];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Presence store unavailable during {Operation}; presence may lag until it recovers")]
    private static partial void LogStoreFailed(ILogger logger, Exception exception, string operation);
}
