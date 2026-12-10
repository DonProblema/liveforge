using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Leaderboards;

/// <summary>
/// Reads rankings from Redis while a season is live, and from Postgres when the season is closed or Redis is
/// unavailable. The Postgres path is slower but returns the same ranks, so a Redis outage degrades latency, not
/// correctness.
/// </summary>
public sealed partial class RankingReader(IRankingStore rankingStore, IScoreEntryStore entryStore, ILogger<RankingReader> logger)
{
    public async Task<IReadOnlyList<RankedEntry>> GetRangeAsync(
        Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken)
    {
        if (!season.IsClosed)
        {
            try
            {
                return await rankingStore.GetRangeAsync(season, sortOrder, offset, count, cancellationToken);
            }
            catch (RankingStoreUnavailableException exception)
            {
                OnFallback(exception, "get_range");
            }
        }

        return await entryStore.GetRangeAsync(season, sortOrder, offset, count, cancellationToken);
    }

    public async Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken)
    {
        if (!season.IsClosed)
        {
            try
            {
                return await rankingStore.GetEntryAsync(season, sortOrder, playerId, cancellationToken);
            }
            catch (RankingStoreUnavailableException exception)
            {
                OnFallback(exception, "get_entry");
            }
        }

        return await entryStore.GetEntryAsync(season, sortOrder, playerId, cancellationToken);
    }

    private void OnFallback(RankingStoreUnavailableException exception, string operation)
    {
        LeaderboardMetrics.RankingStoreFailed(operation);
        LogFallback(logger, exception, operation);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ranking store unavailable for {Operation}; serving from Postgres")]
    private static partial void LogFallback(ILogger logger, Exception exception, string operation);
}
