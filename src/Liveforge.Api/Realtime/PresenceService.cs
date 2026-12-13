using Liveforge.Application.Abstractions.Presence;
using Liveforge.Application.Presence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Liveforge.Api.Realtime;

/// <summary>
/// Keeps this instance's presence alive and the lobby informed:
/// <list type="bullet">
/// <item><b>Heartbeat:</b> renews every player connected here, so their entries do not expire. If this instance dies,
/// they stop being renewed and go offline after the TTL.</item>
/// <item><b>Sweep and broadcast:</b> every instance ticks, but one wins each interval (a short Redis lock). It removes
/// expired players and, if anyone came or went, pushes the online count to the lobby once, through the backplane.
/// With N instances, clients still get one update per interval.</item>
/// <item><b>Graceful shutdown:</b> a deploy takes this instance's players offline at once, not after the TTL. Players
/// that reconnect to another instance come straight back online.</item>
/// </list>
/// </summary>
internal sealed partial class PresenceService(
    PresenceTracker tracker,
    IPresenceStore store,
    IHubContext<LobbyHub, ILobbyClient> lobby,
    TimeProvider timeProvider,
    IOptions<PresenceOptions> options,
    ILogger<PresenceService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        PresenceMetrics.ObserveLocalPlayers(() => tracker.LocalPlayerCount);
        return Task.WhenAll(HeartbeatAsync(stoppingToken), SweepAsync(stoppingToken));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await tracker.LeaveAllAsync(cancellationToken);
    }

    private async Task HeartbeatAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.HeartbeatInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await tracker.HeartbeatAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task SweepAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.BroadcastInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var count = await store.SweepAsync(timeProvider.GetUtcNow(), options.Value.BroadcastInterval, stoppingToken);
                    if (count is not null)
                    {
                        await lobby.Clients.Group(LobbyHub.LobbyGroup).OnlineCountChanged(count.Value);
                        RealtimeMetrics.MessageSent("online_count_changed");
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    RealtimeMetrics.Failure("online_count_changed");
                    LogSweepFailed(logger, exception);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Presence sweep failed; will retry on the next tick")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
