using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Rewards;

/// <summary>
/// Puts end-of-season prizes in the inboxes of the top finishers of every closed season not granted yet. Run by the
/// rollover job right after closing seasons, on every instance: granting is idempotent and only one instance wins
/// each season. A crash between closing and granting is harmless, since the next tick finds the season still
/// waiting. Prizes are claimed by the player (an inbox, not a silent credit) so the client can celebrate them.
/// </summary>
public sealed partial class GrantSeasonPrizesHandler(
    ISeasonPrizeStore prizes,
    TimeProvider timeProvider,
    ILogger<GrantSeasonPrizesHandler> logger)
{
    /// <summary>Seasons handled per call; any backlog is worked through on later ticks.</summary>
    public const int BatchSize = 20;

    /// <returns>The number of prizes this call granted.</returns>
    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var granted = 0;

        foreach (var seasonId in await prizes.GetSeasonsAwaitingPrizesAsync(BatchSize, cancellationToken))
        {
            var count = await prizes.GrantAsync(seasonId, SeasonPrizeTable.Tiers, Currency.Coins, RewardClock.Now(timeProvider), cancellationToken);
            if (count is null)
            {
                continue; // Another instance granted it first.
            }

            granted += count.Value;
            RewardMetrics.PrizesGranted(count.Value);
            LogPrizesGranted(logger, count.Value, seasonId);
        }

        return granted;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Granted {Count} prizes for season {SeasonId}")]
    private static partial void LogPrizesGranted(ILogger logger, int count, Guid seasonId);
}
