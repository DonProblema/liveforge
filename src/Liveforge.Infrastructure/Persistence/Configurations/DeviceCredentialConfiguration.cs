using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class DeviceCredentialConfiguration : IEntityTypeConfiguration<DeviceCredential>
{
    public void Configure(EntityTypeBuilder<DeviceCredential> builder)
    {
        builder.ToTable("device_credentials");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.Property(d => d.DeviceId)
            .HasConversion(id => id.Value, value => DeviceId.FromTrusted(value))
            .HasMaxLength(DeviceId.MaxLength)
            .IsRequired();

        // One guest account per device; also the guard against two concurrent first sign-ins.
        builder.HasIndex(d => d.DeviceId).IsUnique();

        builder.Property(d => d.SecretHash).HasMaxLength(64).IsFixedLength().IsRequired();

        builder.HasOne<Player>()
            .WithMany()
            .HasForeignKey(d => d.PlayerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
