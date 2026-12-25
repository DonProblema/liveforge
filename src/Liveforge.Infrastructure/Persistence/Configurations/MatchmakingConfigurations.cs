using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;
using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class DuelConfiguration : IEntityTypeConfiguration<Duel>
{
    public void Configure(EntityTypeBuilder<Duel> builder)
    {
        builder.ToTable("duels");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(16);

        // The settlement job only looks at open duels, a tiny part of the table.
        builder.HasIndex(d => d.CreatedAt).HasFilter("status = 'Open'").HasDatabaseName("ix_duels_open");

        builder.HasOne<Leaderboard>().WithMany().HasForeignKey(d => d.LeaderboardId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(d => d.Players).WithOne().HasForeignKey(p => p.DuelId).OnDelete(DeleteBehavior.Cascade);

        // Of two instances settling the same duel, the second UPDATE matches no row: ratings move once.
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
    }
}

internal sealed class DuelPlayerConfiguration : IEntityTypeConfiguration<DuelPlayer>
{
    public void Configure(EntityTypeBuilder<DuelPlayer> builder)
    {
        builder.ToTable("duel_players");
        builder.HasKey(p => new { p.DuelId, p.PlayerId });
        builder.Property(p => p.Result).HasConversion<string>().HasMaxLength(16);
        builder.Ignore(p => p.HasForfeited);

        // A player's duels: "do I have one to start?" is asked on every join.
        builder.HasIndex(p => p.PlayerId);

        builder.HasOne<Player>().WithMany().HasForeignKey(p => p.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<MatchSession>().WithMany().HasForeignKey(p => p.MatchId).OnDelete(DeleteBehavior.SetNull);

        // Of two concurrent starts, one wins: a duel is one attempt per player.
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
    }
}

internal sealed class PlayerRatingConfiguration : IEntityTypeConfiguration<PlayerRating>
{
    public void Configure(EntityTypeBuilder<PlayerRating> builder)
    {
        builder.ToTable("player_ratings", table =>
            table.HasCheckConstraint("ck_player_ratings_rating_non_negative", "rating >= 0"));
        builder.HasKey(r => new { r.PlayerId, r.LeaderboardId });
        builder.Ignore(r => r.Duels);
        builder.Ignore(r => r.IsProvisional);

        builder.HasOne<Player>().WithMany().HasForeignKey(r => r.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Leaderboard>().WithMany().HasForeignKey(r => r.LeaderboardId).OnDelete(DeleteBehavior.Restrict);

        // Two duels of one player settled at the same time must both count: the second is retried on the new rating.
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
    }
}
