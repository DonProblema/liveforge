using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class ScoreEntryConfiguration : IEntityTypeConfiguration<ScoreEntry>
{
    public void Configure(EntityTypeBuilder<ScoreEntry> builder)
    {
        builder.ToTable("score_entries");

        // One row per player and season: the player's best.
        builder.HasKey(e => new { e.SeasonId, e.PlayerId });

        // Ranking queries (Redis fallback, season close) scan a season ordered by score.
        builder.HasIndex(e => new { e.SeasonId, e.Score });

        builder.HasOne<Season>()
            .WithMany()
            .HasForeignKey(e => e.SeasonId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Player>()
            .WithMany()
            .HasForeignKey(e => e.PlayerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
