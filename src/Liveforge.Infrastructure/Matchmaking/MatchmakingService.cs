using Liveforge.Application.Abstractions.Matchmaking;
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
/// </summary>
internal sealed partial class MatchmakingService(
    IServiceScopeFactory scopeFactory,
    IMatchmakingStore store,
    TimeProvider timeProvider,
    IOptions<MatchmakingOptions> options,
    ILogger<MatchmakingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.TickInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (await RunAsync("tick", _ => store.TryBeginTickAsync(options.Value.TickInterval, stoppingToken), whenFailed: true))
                {
                    await RunAsync("pair", Pair, whenFailed: 0);
                    await RunAsync("settle", Settle, whenFailed: 0);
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
