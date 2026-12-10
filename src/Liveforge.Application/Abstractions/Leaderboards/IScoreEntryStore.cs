using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Abstractions.Leaderboards;

/// <summary>
/// Best score per player and season, in Postgres: the system of record. Every query here can also answer
/// ranking reads, which is what makes Redis optional for correctness.
/// </summary>
public interface IScoreEntryStore
{
    /// <summary>
    /// Stores the score if it is the player's first in the season or beats their best. Atomic, so concurrent
    /// submissions from the same player can never replace a better score with a worse one.
    /// </summary>
    /// <returns><c>true</c> if the score became the player's new best.</returns>
    Task<bool> SubmitBestAsync(Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, CancellationToken cancellationToken);

    Task<IReadOnlyList<RankedEntry>> GetRangeAsync(Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken);

    Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: marks the season closed and writes every entry's final rank. Only one caller can win
    /// (the status change is conditional), so several instances may run the rollover job safely.
    /// </summary>
    /// <returns><c>true</c> if this call closed the season; <c>false</c> if it was already closed.</returns>
    Task<bool> CloseSeasonAsync(Season season, SortOrder sortOrder, DateTimeOffset now, CancellationToken cancellationToken);
}
