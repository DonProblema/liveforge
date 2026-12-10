using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Abstractions.Leaderboards;

/// <summary>Outcome of <see cref="IScoreEntryStore.SubmitBestAsync"/>.</summary>
public enum ScoreWrite
{
    /// <summary>First score of the player in the season, or better than the stored one.</summary>
    Improved,
    /// <summary>The stored score is as good or better, and was kept.</summary>
    NotImproved,
    /// <summary>The season is closed, so nothing was written.</summary>
    SeasonClosed,
}

/// <summary>
/// Best score per player and season, in Postgres: the system of record. Every query here can also answer
/// ranking reads, which is what makes Redis optional for correctness.
/// </summary>
public interface IScoreEntryStore
{
    /// <summary>
    /// Stores the score if it is the player's first in the season or beats their best. Atomic, so concurrent
    /// submissions from the same player can never replace a better score with a worse one. The same statement checks
    /// that the season is still active, so the answer never depends on a season read earlier (or cached) by the caller.
    /// </summary>
    Task<ScoreWrite> SubmitBestAsync(Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, CancellationToken cancellationToken);

    Task<IReadOnlyList<RankedEntry>> GetRangeAsync(Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken);

    Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: marks the season closed and writes every entry's final rank. Only one caller can win
    /// (the status change is conditional), so several instances may run the rollover job safely.
    /// </summary>
    /// <returns><c>true</c> if this call closed the season; <c>false</c> if it was already closed.</returns>
    Task<bool> CloseSeasonAsync(Season season, SortOrder sortOrder, DateTimeOffset now, CancellationToken cancellationToken);
}
