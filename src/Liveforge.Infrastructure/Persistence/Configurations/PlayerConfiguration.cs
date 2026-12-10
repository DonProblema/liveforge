using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class PlayerConfiguration : IEntityTypeConfiguration<Player>
{
    public void Configure(EntityTypeBuilder<Player> builder)
    {
        builder.ToTable("players");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.DisplayName)
            .HasConversion(name => name.Value, value => DisplayName.FromTrusted(value))
            .HasMaxLength(DisplayName.MaxLength)
            .IsRequired();

        builder.Property(p => p.AvatarId)
            .HasConversion(avatar => avatar.Value, value => AvatarId.FromTrusted(value))
            .HasMaxLength(AvatarId.MaxLength)
            .IsRequired();

        builder.Property(p => p.Email)
            .HasConversion(email => email!.Value, value => Email.FromTrusted(value))
            .HasMaxLength(Email.MaxLength);

        // Guests have no email, so uniqueness only applies to accounts that have one.
        builder.HasIndex(p => p.Email)
            .IsUnique()
            .HasFilter("email IS NOT NULL");

        builder.Property(p => p.PasswordHash).HasMaxLength(256);

        builder.Ignore(p => p.HasCredentials);
        builder.Ignore(p => p.IsGuest);
    }
}
