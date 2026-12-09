using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence;

/// <summary>
/// The system of record. Every state change that matters (accounts, scores, wallet movements,
/// season results) is persisted here; Redis only holds projections that can be rebuilt from it.
/// </summary>
public sealed class LiveforgeDbContext(DbContextOptions<LiveforgeDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("liveforge");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LiveforgeDbContext).Assembly);
    }
}
