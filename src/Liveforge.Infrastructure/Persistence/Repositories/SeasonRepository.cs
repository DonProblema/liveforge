using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Leaderboards;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class SeasonRepository(LiveforgeDbContext dbContext) : ISeasonRepository
{
    private const int MaxOpenAttempts = 3;

    public async Task<Season> GetOrOpenAsync(
        Leaderboard leaderboard, SeasonWindow window, DateTimeOffset now, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxOpenAttempts; attempt++)
        {
            var existing = await FindAsync(leaderboard.Id, window.StartsAt, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }

            // Insert-if-absent in one statement: concurrent callers race on the unique (leaderboard, starts_at)
            // index and the losers do nothing, then read the winner's row.
            var candidate = Season.Open(leaderboard, number: 1, window, now);
            await dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO liveforge.seasons (id, leaderboard_id, number, starts_at, ends_at, status, opened_at)
                SELECT {candidate.Id}, {leaderboard.Id}, COALESCE(MAX(number), 0) + 1, {window.StartsAt}, {window.EndsAt},
                       {nameof(SeasonStatus.Active)}, {now}
                FROM liveforge.seasons
                WHERE leaderboard_id = {leaderboard.Id}
                ON CONFLICT DO NOTHING
                """,
                cancellationToken);
        }

        // Only reachable if season numbers keep colliding, i.e. windows for the same leaderboard opening concurrently.
        return await FindAsync(leaderboard.Id, window.StartsAt, cancellationToken)
               ?? throw new InvalidOperationException($"Could not open a season for leaderboard {leaderboard.Key}.");
    }

    public Task<Season?> GetByNumberAsync(Guid leaderboardId, int number, CancellationToken cancellationToken) =>
        dbContext.Seasons.AsNoTracking()
            .SingleOrDefaultAsync(s => s.LeaderboardId == leaderboardId && s.Number == number, cancellationToken);

    public async Task<IReadOnlyList<Season>> GetEndedActiveAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await dbContext.Seasons.AsNoTracking()
            .Where(s => s.Status == SeasonStatus.Active && s.EndsAt <= now)
            .ToListAsync(cancellationToken);

    private Task<Season?> FindAsync(Guid leaderboardId, DateTimeOffset startsAt, CancellationToken cancellationToken) =>
        dbContext.Seasons.AsNoTracking()
            .SingleOrDefaultAsync(s => s.LeaderboardId == leaderboardId && s.StartsAt == startsAt, cancellationToken);
}
