using Liveforge.Domain.Economy;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;
using Liveforge.Domain.Players;
using Liveforge.Domain.Rewards;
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

    public DbSet<Leaderboard> Leaderboards => Set<Leaderboard>();

    public DbSet<Season> Seasons => Set<Season>();

    public DbSet<ScoreEntry> ScoreEntries => Set<ScoreEntry>();

    public DbSet<MatchSession> MatchSessions => Set<MatchSession>();

    public DbSet<Duel> Duels => Set<Duel>();

    public DbSet<PlayerRating> PlayerRatings => Set<PlayerRating>();

    public DbSet<Wallet> Wallets => Set<Wallet>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<StoreOffer> StoreOffers => Set<StoreOffer>();

    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();

    public DbSet<Purchase> Purchases => Set<Purchase>();

    public DbSet<Reward> Rewards => Set<Reward>();

    public DbSet<DailyStreak> DailyStreaks => Set<DailyStreak>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LiveforgeDbContext).Assembly);
    }
}
