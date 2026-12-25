using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class DuelRepository(LiveforgeDbContext dbContext) : IDuelRepository
{
    public Task<Duel?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Duels.Include(d => d.Players).SingleOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<Duel?> GetAwaitingStartAsync(Guid playerId, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.Duels.AsNoTracking()
            .Include(d => d.Players)
            .Where(d => d.Status == DuelStatus.Open && d.StartBy >= now
                && d.Players.Any(p => p.PlayerId == playerId && p.MatchId == null && p.ForfeitedAt == null))
            .OrderBy(d => d.StartBy)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetSettleableAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken)
    {
        // The same rule as Duel.TrySettle, which has the last word.
        var deadline = now - Duel.SettlementGrace;
        return await dbContext.Duels.AsNoTracking()
            .Where(d => d.Status == DuelStatus.Open
                && d.Players.All(p => p.ForfeitedAt != null
                    || (p.MatchId == null
                        ? d.StartBy < deadline
                        : dbContext.MatchSessions.Any(m => m.Id == p.MatchId && (m.Status != MatchStatus.Open || m.ExpiresAt < deadline)))))
            .OrderBy(d => d.CreatedAt)
            .Select(d => d.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> AnyOpenAsync(CancellationToken cancellationToken) =>
        dbContext.Duels.AsNoTracking().AnyAsync(d => d.Status == DuelStatus.Open, cancellationToken);

    public async Task<IReadOnlyList<MatchSession>> GetMatchesAsync(Duel duel, CancellationToken cancellationToken)
    {
        var ids = duel.Players.Where(p => p.MatchId is not null).Select(p => p.MatchId!.Value).ToArray();
        return await dbContext.MatchSessions.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(cancellationToken);
    }

    public void Add(Duel duel) => dbContext.Duels.Add(duel);
}

internal sealed class PlayerRatingRepository(LiveforgeDbContext dbContext) : IPlayerRatingRepository
{
    public Task<PlayerRating?> GetAsync(Guid playerId, Guid leaderboardId, CancellationToken cancellationToken) =>
        dbContext.PlayerRatings.SingleOrDefaultAsync(r => r.PlayerId == playerId && r.LeaderboardId == leaderboardId, cancellationToken);

    public async Task<IReadOnlyList<PlayerRating>> GetAllAsync(Guid playerId, CancellationToken cancellationToken) =>
        await dbContext.PlayerRatings.AsNoTracking().Where(r => r.PlayerId == playerId).ToListAsync(cancellationToken);

    public void Add(PlayerRating rating) => dbContext.PlayerRatings.Add(rating);
}
