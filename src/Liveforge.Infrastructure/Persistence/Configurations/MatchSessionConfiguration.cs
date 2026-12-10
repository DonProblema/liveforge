using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class MatchSessionConfiguration : IEntityTypeConfiguration<MatchSession>
{
    public void Configure(EntityTypeBuilder<MatchSession> builder)
    {
        builder.ToTable("match_sessions");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();

        builder.Property(m => m.SigningKey).HasMaxLength(MatchSignature.KeyBytes).IsRequired();
        builder.Property(m => m.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(m => m.RejectionCode).HasMaxLength(64);

        // A player's recent matches (anti-cheat review, support).
        builder.HasIndex(m => new { m.PlayerId, m.StartedAt });

        builder.HasOne<Player>().WithMany().HasForeignKey(m => m.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Leaderboard>().WithMany().HasForeignKey(m => m.LeaderboardId).OnDelete(DeleteBehavior.Restrict);

        // Optimistic concurrency on xmin: of two concurrent submissions for one match, the second UPDATE matches
        // no row and fails, so a match gets exactly one result.
        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();
    }
}
