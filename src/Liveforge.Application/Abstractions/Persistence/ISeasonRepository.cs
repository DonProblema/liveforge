using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Abstractions.Persistence;

public interface ISeasonRepository
{
    /// <summary>
    /// Returns the season for <paramref name="window"/>, creating it if needed. Safe to call concurrently from
    /// several instances: exactly one season row exists per leaderboard and window.
    /// </summary>
    Task<Season> GetOrOpenAsync(Leaderboard leaderboard, SeasonWindow window, DateTimeOffset now, CancellationToken cancellationToken);

    Task<Season?> GetByNumberAsync(Guid leaderboardId, int number, CancellationToken cancellationToken);

    /// <summary>Active seasons whose window is over: the ones the rollover job must close.</summary>
    Task<IReadOnlyList<Season>> GetEndedActiveAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
