using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Abstractions.Leaderboards;

/// <summary>
/// Fast ranking projection (Redis sorted sets). It may lag behind or lose data; implementations rebuild
/// themselves from <see cref="IScoreEntryStore"/> and throw <see cref="RankingStoreUnavailableException"/>
/// when they cannot answer, so callers can fall back to Postgres.
/// </summary>
public interface IRankingStore
{
    /// <summary>
    /// Records a player's best score if it beats the one stored, and reports how the ranking moved.
    /// </summary>
    /// <param name="maxOvertaken">At most this many overtaken players are returned.</param>
    /// <returns>
    /// <c>null</c> when nothing moved (the stored score was as good) or when the ranking is not fully loaded yet,
    /// so ranks would be wrong. The score is recorded either way.
    /// </returns>
    Task<RankChange?> RecordAsync(
        Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, int maxOvertaken, CancellationToken cancellationToken);

    Task<IReadOnlyList<RankedEntry>> GetRangeAsync(Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken);

    Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken);

    /// <summary>Keeps a closed season's ranking around for a while (e.g. "last week's winners"), then lets it expire.</summary>
    Task RetireAsync(Season season, TimeSpan retainFor, CancellationToken cancellationToken);
}

public sealed class RankingStoreUnavailableException : Exception
{
    public RankingStoreUnavailableException() { }

    public RankingStoreUnavailableException(string message) : base(message) { }

    public RankingStoreUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
