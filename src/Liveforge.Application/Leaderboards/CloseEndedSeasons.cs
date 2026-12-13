using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Persistence;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Leaderboards;

/// <summary>
/// Closes every season whose window is over: freezes final ranks in Postgres (atomically, once) and lets the
/// Redis ranking expire after a grace period. Run periodically by the rollover job on every instance.
/// End-of-season prizes are granted from the final ranks written here (see <c>GrantSeasonPrizesHandler</c>).
/// </summary>
public sealed partial class CloseEndedSeasonsHandler(
    ISeasonRepository seasons,
    ILeaderboardRepository leaderboards,
    IScoreEntryStore entries,
    IRankingStore rankings,
    TimeProvider timeProvider,
    ILogger<CloseEndedSeasonsHandler> logger)
{
    /// <summary>How long a closed season's Redis ranking is kept for "last season" views.</summary>
    public static readonly TimeSpan ClosedRankingRetention = TimeSpan.FromDays(7);

    /// <returns>The number of seasons this call closed.</returns>
    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var closed = 0;

        foreach (var season in await seasons.GetEndedActiveAsync(now, cancellationToken))
        {
            var leaderboard = await leaderboards.GetByIdAsync(season.LeaderboardId, cancellationToken);
            if (leaderboard is null)
            {
                continue;
            }

            if (!await entries.CloseSeasonAsync(season, leaderboard.SortOrder, now, cancellationToken))
            {
                continue; // Another instance closed it first.
            }

            closed++;
            LeaderboardMetrics.SeasonClosed(leaderboard.Key.Value);
            LogSeasonClosed(logger, leaderboard.Key.Value, season.Number);

            try
            {
                await rankings.RetireAsync(season, ClosedRankingRetention, cancellationToken);
            }
            catch (RankingStoreUnavailableException exception)
            {
                // Harmless: reads of closed seasons go to Postgres. The key just lives until Redis evicts it.
                LeaderboardMetrics.RankingStoreFailed("retire");
                LogRetireFailed(logger, exception, leaderboard.Key.Value, season.Number);
            }
        }

        return closed;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Closed season {SeasonNumber} of {Leaderboard}")]
    private static partial void LogSeasonClosed(ILogger logger, string leaderboard, int seasonNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not expire the ranking of season {SeasonNumber} of {Leaderboard}")]
    private static partial void LogRetireFailed(ILogger logger, Exception exception, string leaderboard, int seasonNumber);
}
