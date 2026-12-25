using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Matchmaking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Liveforge.Infrastructure.Matchmaking;

/// <summary>
/// Pairs the queue and settles finished duels on a timer. Every instance ticks and one of them works each interval
/// (a short Redis lock), so a crashed instance is replaced on the next tick. The lock only saves work: both steps
/// stay correct if two instances run them at once. Without Redis there is no queue, but duels still settle.
/// <para>
/// With nobody waiting and no duel being played it rests: it looks again when a player of this instance starts
/// searching, or after <see cref="MatchmakingOptions.IdleTickInterval"/>. An empty server then leaves Redis and Postgres
/// alone, which is what lets a serverless database go to sleep.
/// </para>
/// </summary>
internal sealed partial class MatchmakingService(
    IServiceScopeFactory scopeFactory,
    IMatchmakingStore store,
    MatchmakingSignal signal,
    TimeProvider timeProvider,
    IOptions<MatchmakingOptions> options,
    ILogger<MatchmakingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var resting = false;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (resting)
                {
                    await signal.WaitAsync(options.Value.IdleTickInterval, timeProvider, stoppingToken);
                }
                else
                {
                    await Task.Delay(options.Value.TickInterval, timeProvider, stoppingToken);
                }

                // Losing the lock says nothing about whether there is work: only a round of our own may decide to rest.
                if (await RunAsync("tick", _ => store.TryBeginTickAsync(options.Value.TickInterval, stoppingToken), whenFailed: true))
                {
                    var paired = await RunAsync("pair", Pair, whenFailed: 0);
                    var settled = await RunAsync("settle", Settle, whenFailed: 0);
                    resting = paired == 0 && settled == 0 && !await RunAsync("look", IsAnythingGoingOn, whenFailed: true);
                }
                else
                {
                    resting = false;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }

        Task<int> Pair(IServiceProvider services) =>
            services.GetRequiredService<PairWaitingPlayersHandler>().HandleAsync(stoppingToken);

        Task<int> Settle(IServiceProvider services) =>
            services.GetRequiredService<SettleDuelsHandler>().HandleAsync(stoppingToken);

        async Task<bool> IsAnythingGoingOn(IServiceProvider services) =>
            (await store.GetModesAsync(stoppingToken)).Count > 0
            || await services.GetRequiredService<IDuelRepository>().AnyOpenAsync(stoppingToken);
    }

    /// <summary>Runs a step in its own scope and keeps the loop alive if it fails: the next tick retries.</summary>
    private async Task<T> RunAsync<T>(string step, Func<IServiceProvider, Task<T>> action, T whenFailed)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            return await action(scope.ServiceProvider);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MatchmakingMetrics.Failure(step);
            LogStepFailed(logger, exception, step);
            return whenFailed;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Matchmaking step {Step} failed; will retry on the next tick")]
    private static partial void LogStepFailed(ILogger logger, Exception exception, string step);
}
