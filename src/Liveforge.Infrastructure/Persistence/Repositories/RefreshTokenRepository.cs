using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class RefreshTokenRepository(LiveforgeDbContext dbContext) : IRefreshTokenRepository
{
    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public async Task<IReadOnlyList<RefreshToken>> GetActiveInFamilyAsync(Guid familyId, CancellationToken cancellationToken) =>
        await dbContext.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

    public void Add(RefreshToken token) => dbContext.RefreshTokens.Add(token);
}
