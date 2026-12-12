using Liveforge.Domain.Players;
using Liveforge.Domain.Rewards;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class RewardConfiguration : IEntityTypeConfiguration<Reward>
{
    public void Configure(EntityTypeBuilder<Reward> builder)
    {
        builder.ToTable("rewards", table =>
        {
            table.HasCheckConstraint("ck_rewards_amount_positive", "amount > 0");
            // A claimed reward always records what it paid, so a repeated claim can answer the same.
            table.HasCheckConstraint("ck_rewards_claim_complete", "(claimed_at IS NULL) = (balance_after IS NULL)");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.Currency).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.SourceKey).HasMaxLength(Reward.MaxSourceKeyLength).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(Reward.MaxDescriptionLength).IsRequired();

        // The guarantee behind "granted once": one daily reward per day, one prize per season, whatever retries,
        // reruns or concurrent instances do.
        builder.HasIndex(r => new { r.PlayerId, r.SourceKey }).IsUnique();

        // The inbox: a player's unclaimed rewards, oldest first.
        builder.HasIndex(r => new { r.PlayerId, r.CreatedAt })
            .HasFilter("claimed_at IS NULL")
            .HasDatabaseName("ix_rewards_pending");

        builder.HasOne<Player>().WithMany().HasForeignKey(r => r.PlayerId).OnDelete(DeleteBehavior.Cascade);

        // Of two concurrent claims of the same reward, the second UPDATE matches no row and is retried (and replays).
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        builder.Ignore(r => r.IsClaimed);
    }
}

internal sealed class DailyStreakConfiguration : IEntityTypeConfiguration<DailyStreak>
{
    public void Configure(EntityTypeBuilder<DailyStreak> builder)
    {
        builder.ToTable("daily_streaks", table =>
            table.HasCheckConstraint("ck_daily_streaks_current_within_longest", "current >= 0 AND longest >= current"));
        builder.HasKey(s => s.PlayerId);
        builder.Property(s => s.PlayerId).ValueGeneratedNever();

        builder.HasOne<Player>().WithMany().HasForeignKey(s => s.PlayerId).OnDelete(DeleteBehavior.Cascade);

        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
    }
}
