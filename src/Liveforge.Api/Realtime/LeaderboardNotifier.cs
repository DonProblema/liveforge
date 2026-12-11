using System.Collections.Concurrent;
using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Application.Leaderboards;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Liveforge.Api.Realtime;

/// <summary>
/// Turns leaderboard events into pushes, off the request path:
/// <list type="bullet">
/// <item><b>Overtaken</b>: sent right away to each player the new best pushed down (the nearest few).</item>
/// <item><b>TopChanged</b>: a new best inside the top only marks the leaderboard as changed; a timer sends each
/// changed top at most once per interval. A burst of 500 submissions becomes one message, not 500.</item>
/// </list>
/// Through the Redis backplane, a message sent here reaches the player's connection whichever instance holds it.
/// Each instance only coalesces its own events, so with N instances a top can be pushed up to N times per interval.
/// </summary>
internal sealed partial class LeaderboardNotifier(
    LeaderboardEventQueue queue,
    IHubContext<LeaderboardHub, ILeaderboardClient> hub,
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IOptions<RealtimeOptions> options,
    ILogger<LeaderboardNotifier> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<string, byte> _changedTops = new();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(ProcessEventsAsync(stoppingToken), PushChangedTopsAsync(stoppingToken));

    private async Task ProcessEventsAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var recorded in queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (recorded.Change.Rank <= LeaderboardHub.TopSize)
                {
                    _changedTops.TryAdd(recorded.LeaderboardKey, 0);
                }

                if (recorded.Change.Overtaken.Count > 0)
                {
                    await NotifyOvertakenAsync(recorded, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task NotifyOvertakenAsync(PersonalBestRecorded recorded, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var rows = await scope.ServiceProvider.GetRequiredService<LeaderboardQueryContext>().ToRowsAsync(
                [new RankedEntry(recorded.Change.Rank, recorded.PlayerId, recorded.Score)], stoppingToken);
            var by = rows[0];

            foreach (var overtaken in recorded.Change.Overtaken)
            {
                await hub.Clients.User(overtaken.PlayerId.ToString()).Overtaken(new OvertakenNotification(
                    recorded.LeaderboardKey, recorded.SeasonNumber, overtaken.Rank, overtaken.Score, by));
                RealtimeMetrics.MessageSent("overtaken");
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            RealtimeMetrics.Failure("overtaken");
            LogSendFailed(logger, exception, "Overtaken", recorded.LeaderboardKey);
        }
    }

    private async Task PushChangedTopsAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.TopChangesInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var key in _changedTops.Keys)
                {
                    if (_changedTops.TryRemove(key, out _))
                    {
                        await PushTopAsync(key, stoppingToken);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task PushTopAsync(string key, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var top = await scope.ServiceProvider.GetRequiredService<GetLeaderboardHandler>().HandleAsync(
                new GetLeaderboardQuery(key, LeaderboardHub.TopSize), stoppingToken);
            if (!top.IsSuccess)
            {
                return;
            }

            await hub.Clients.Group(LeaderboardHub.GroupName(key)).TopChanged(top.Value);
            RealtimeMetrics.MessageSent("top_changed");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            RealtimeMetrics.Failure("top_changed");
            LogSendFailed(logger, exception, "TopChanged", key);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not send {Message} for leaderboard {Leaderboard}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string message, string leaderboard);
}
