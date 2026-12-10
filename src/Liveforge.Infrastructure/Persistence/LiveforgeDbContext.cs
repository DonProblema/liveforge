using Liveforge.Domain.Players;
using Liveforge.Domain.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence;

/// <summary>
/// The system of record. Every state change that matters (accounts, scores, wallet movements,
/// season results) is persisted here; Redis only holds projections that can be rebuilt from it.
/// </summary>
public sealed class LiveforgeDbContext(DbContextOptions<LiveforgeDbContext> options) : DbContext(options)
{
    public const string Schema = "liveforge";

    public DbSet<Player> Players => Set<Player>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<DeviceCredential> DeviceCredentials => Set<DeviceCredential>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LiveforgeDbContext).Assembly);
    }
}
