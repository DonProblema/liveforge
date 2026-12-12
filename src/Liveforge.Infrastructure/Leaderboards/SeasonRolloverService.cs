using System.ComponentModel.DataAnnotations;
using Liveforge.Application.Leaderboards;
using Liveforge.Application.Rewards;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Liveforge.Infrastructure.Leaderboards;

public sealed class SeasonRolloverOptions
{
    public const string SectionName = "Leaderboards:Rollover";

    public bool Enabled { get; set; } = true;

    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Periodically closes ended seasons, then grants their prizes. Runs on every API instance: both steps are
/// idempotent and only one instance can win each season (see <c>IScoreEntryStore.CloseSeasonAsync</c> and
/// <c>ISeasonPrizeStore.GrantAsync</c>), so no leader election is needed.
/// </summary>
internal sealed partial class SeasonRolloverService(
    IServiceScopeFactory scopeFactory,
    IOptions<SeasonRolloverOptions> options,
    ILogger<SeasonRolloverService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CloseEndedSeasonsHandler>().HandleAsync(stoppingToken);

                // Also picks up seasons closed on an earlier tick whose prizes failed or were interrupted.
                await scope.ServiceProvider.GetRequiredService<GrantSeasonPrizesHandler>().HandleAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Keep the loop alive: the next tick retries.
                LogRolloverFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Season rollover failed; will retry on the next tick")]
    private static partial void LogRolloverFailed(ILogger logger, Exception exception);
}
