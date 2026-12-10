using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Leaderboards;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class LeaderboardRepository(LiveforgeDbContext dbContext) : ILeaderboardRepository
{
    public Task<Leaderboard?> GetByKeyAsync(LeaderboardKey key, CancellationToken cancellationToken) =>
        dbContext.Leaderboards.AsNoTracking().SingleOrDefaultAsync(l => l.Key == key, cancellationToken);

    public Task<Leaderboard?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Leaderboards.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Leaderboard>> GetAllAsync(CancellationToken cancellationToken) =>
        await dbContext.Leaderboards.AsNoTracking().OrderBy(l => l.Name).ToListAsync(cancellationToken);

    public void Add(Leaderboard leaderboard) => dbContext.Leaderboards.Add(leaderboard);
}
