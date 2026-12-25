using Liveforge.Domain.Leaderboards;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class LeaderboardConfiguration : IEntityTypeConfiguration<Leaderboard>
{
    private static readonly Guid EndlessRunId = Guid.Parse("019ad7a0-0000-7000-8000-000000000001");
    private static readonly Guid TimeTrialId = Guid.Parse("019ad7a0-0000-7000-8000-000000000002");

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

        // Stored as rules_* columns of the leaderboard row.
        builder.OwnsOne(l => l.Rules, rules =>
        {
            rules.HasData(
                new
                {
                    LeaderboardId = EndlessRunId,
                    MinScore = 0L,
                    MaxScore = 10_000_000L,
                    MaxScorePerSecond = (double?)2_000,
                    ScoreIsRunTimeMilliseconds = false,
                    // A first-timer who never jumps loses their three lives in Running Worker in 6.5 to 15 s.
                    MinMatchDuration = TimeSpan.FromSeconds(5),
                    MaxMatchDuration = TimeSpan.FromHours(1),
                },
                new
                {
                    LeaderboardId = TimeTrialId,
                    MinScore = 20_000L, // milliseconds: no run is faster than 20 s
                    MaxScore = 3_600_000L,
                    MaxScorePerSecond = (double?)null,
                    ScoreIsRunTimeMilliseconds = true,
                    MinMatchDuration = TimeSpan.FromSeconds(20),
                    MaxMatchDuration = TimeSpan.FromHours(1),
                });
        });
        builder.Navigation(l => l.Rules).IsRequired();

        // Default game modes, so a fresh environment is playable. The admin panel (phase 2) will manage the rest.
        var seededAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        builder.HasData(
            new
            {
                Id = EndlessRunId,
                Key = LeaderboardKey.FromTrusted("endless-run"),
                Name = "Endless Run",
                SortOrder = SortOrder.HigherIsBetter,
                ResetSchedule = ResetSchedule.Monthly,
                CreatedAt = seededAt,
            },
            new
            {
                Id = TimeTrialId,
                Key = LeaderboardKey.FromTrusted("time-trial"),
                Name = "Time Trial",
                SortOrder = SortOrder.LowerIsBetter,
                ResetSchedule = ResetSchedule.Monthly,
                CreatedAt = seededAt,
            });
    }
}
