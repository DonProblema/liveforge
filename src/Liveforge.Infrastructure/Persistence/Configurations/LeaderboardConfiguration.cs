using Liveforge.Domain.Leaderboards;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class LeaderboardConfiguration : IEntityTypeConfiguration<Leaderboard>
{
    public void Configure(EntityTypeBuilder<Leaderboard> builder)
    {
        builder.ToTable("leaderboards");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();

        builder.Property(l => l.Key)
            .HasConversion(key => key.Value, value => LeaderboardKey.FromTrusted(value))
            .HasMaxLength(LeaderboardKey.MaxLength)
            .IsRequired();
        builder.HasIndex(l => l.Key).IsUnique();

        builder.Property(l => l.Name).HasMaxLength(Leaderboard.MaxNameLength).IsRequired();
        builder.Property(l => l.SortOrder).HasConversion<string>().HasMaxLength(16);
        builder.Property(l => l.ResetSchedule).HasConversion<string>().HasMaxLength(16);

        // Default game modes, so a fresh environment is playable. The admin panel (phase 2) will manage the rest.
        var seededAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        builder.HasData(
            new
            {
                Id = Guid.Parse("019ad7a0-0000-7000-8000-000000000001"),
                Key = LeaderboardKey.FromTrusted("endless-run"),
                Name = "Endless Run",
                SortOrder = SortOrder.HigherIsBetter,
                ResetSchedule = ResetSchedule.Weekly,
                CreatedAt = seededAt,
            },
            new
            {
                Id = Guid.Parse("019ad7a0-0000-7000-8000-000000000002"),
                Key = LeaderboardKey.FromTrusted("time-trial"),
                Name = "Time Trial",
                SortOrder = SortOrder.LowerIsBetter,
                ResetSchedule = ResetSchedule.Monthly,
                CreatedAt = seededAt,
            });
    }
}
