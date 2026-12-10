using Liveforge.Domain.Leaderboards;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class SeasonConfiguration : IEntityTypeConfiguration<Season>
{
    public void Configure(EntityTypeBuilder<Season> builder)
    {
        builder.ToTable("seasons");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);

        // One season per leaderboard and window, and sequential numbers: the guards for concurrent "open season".
        builder.HasIndex(s => new { s.LeaderboardId, s.StartsAt }).IsUnique();
        builder.HasIndex(s => new { s.LeaderboardId, s.Number }).IsUnique();

        // The rollover job looks for active seasons that have ended.
        builder.HasIndex(s => new { s.Status, s.EndsAt });

        builder.HasOne<Leaderboard>()
            .WithMany()
            .HasForeignKey(s => s.LeaderboardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Ignore(s => s.Window);
        builder.Ignore(s => s.IsClosed);
    }
}
