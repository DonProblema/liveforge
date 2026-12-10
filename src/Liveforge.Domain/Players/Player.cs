using Liveforge.Domain.Common;

namespace Liveforge.Domain.Players;

/// <summary>
/// A player account. Credentials are optional so that guest accounts (device-based)
/// can exist and be upgraded later without changing the player's id or progress.
/// </summary>
public sealed class Player
{
    private Player(Guid id, DisplayName displayName, DateTimeOffset createdAt)
    {
        Id = id;
        DisplayName = displayName;
        AvatarId = AvatarId.Default;
        CreatedAt = createdAt;
    }

    // Required by EF Core for materialisation.
    private Player()
    {
        DisplayName = null!;
        AvatarId = null!;
    }

    /// <summary>UUIDv7: time-ordered, so inserts append to the primary key index instead of fragmenting it.</summary>
    public Guid Id { get; private set; }

    public DisplayName DisplayName { get; private set; }

    public AvatarId AvatarId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Email? Email { get; private set; }

    public string? PasswordHash { get; private set; }

    public bool HasCredentials => Email is not null && PasswordHash is not null;

    /// <summary>A guest plays with a device credential only, until they link an email and password.</summary>
    public bool IsGuest => !HasCredentials;

    public static Player Register(Email email, string passwordHash, DisplayName displayName, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        return new Player(Guid.CreateVersion7(now), displayName, now)
        {
            Email = email,
            PasswordHash = passwordHash,
        };
    }

    public static Player CreateGuest(DisplayName displayName, DateTimeOffset now) =>
        new(Guid.CreateVersion7(now), displayName, now);

    /// <summary>
    /// Upgrades a guest to a full account. The player id, and therefore all progress, stays the same.
    /// </summary>
    public Result LinkCredentials(Email email, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        if (HasCredentials)
        {
            return PlayerErrors.AlreadyLinked;
        }

        Email = email;
        PasswordHash = passwordHash;
        return Result.Success();
    }

    public void Rename(DisplayName displayName) => DisplayName = displayName;

    public void ChangeAvatar(AvatarId avatarId) => AvatarId = avatarId;

    /// <summary>Replaces the stored hash, e.g. when the hashing algorithm parameters are upgraded.</summary>
    public void RehashPassword(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
    }
}
