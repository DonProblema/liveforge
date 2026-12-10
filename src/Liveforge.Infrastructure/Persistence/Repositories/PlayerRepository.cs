using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class PlayerRepository(LiveforgeDbContext dbContext) : IPlayerRepository
{
    public Task<Player?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Players.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<Player?> GetByEmailAsync(Email email, CancellationToken cancellationToken) =>
        dbContext.Players.SingleOrDefaultAsync(p => p.Email == email, cancellationToken);

    public Task<bool> EmailExistsAsync(Email email, CancellationToken cancellationToken) =>
        dbContext.Players.AnyAsync(p => p.Email == email, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> playerIds, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Players
            .AsNoTracking()
            .Where(p => playerIds.Contains(p.Id))
            .Select(p => new { p.Id, p.DisplayName })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.Id, r => r.DisplayName.Value);
    }

    public void Add(Player player) => dbContext.Players.Add(player);
}
