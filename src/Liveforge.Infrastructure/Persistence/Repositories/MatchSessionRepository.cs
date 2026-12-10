using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Matches;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class MatchSessionRepository(LiveforgeDbContext dbContext) : IMatchSessionRepository
{
    public Task<MatchSession?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.MatchSessions.SingleOrDefaultAsync(m => m.Id == id, cancellationToken);

    public void Add(MatchSession match) => dbContext.MatchSessions.Add(match);
}
