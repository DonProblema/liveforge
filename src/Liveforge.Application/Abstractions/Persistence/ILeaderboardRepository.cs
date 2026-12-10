using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Abstractions.Persistence;

public interface ILeaderboardRepository
{
    Task<Leaderboard?> GetByKeyAsync(LeaderboardKey key, CancellationToken cancellationToken);

    Task<Leaderboard?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Leaderboard>> GetAllAsync(CancellationToken cancellationToken);

    void Add(Leaderboard leaderboard);
}
