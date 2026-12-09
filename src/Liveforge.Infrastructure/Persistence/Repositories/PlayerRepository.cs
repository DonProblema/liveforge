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

    public void Add(Player player) => dbContext.Players.Add(player);
}
