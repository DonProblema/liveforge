namespace Liveforge.Domain.Players;

/// <summary>
/// Lets a guest player sign in from one device without email or password.
/// <para>
/// The device id alone is guessable or copyable (it is often derived from hardware), so on first sign-in the server
/// issues a random <i>device secret</i> that the client stores and must present afterwards. Only its hash is kept.
/// </para>
/// </summary>
public sealed class DeviceCredential
{
    private DeviceCredential(Guid id, Guid playerId, DeviceId deviceId, string secretHash, DateTimeOffset now)
    {
        Id = id;
        PlayerId = playerId;
        DeviceId = deviceId;
        SecretHash = secretHash;
        CreatedAt = now;
        LastUsedAt = now;
    }

    // Required by EF Core for materialisation.
    private DeviceCredential()
    {
        DeviceId = null!;
        SecretHash = null!;
    }

    public Guid Id { get; private set; }

    public Guid PlayerId { get; private set; }

    public DeviceId DeviceId { get; private set; }

    public string SecretHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Lets abandoned guest accounts be found and cleaned up later.</summary>
    public DateTimeOffset LastUsedAt { get; private set; }

    public static DeviceCredential Register(Guid playerId, DeviceId deviceId, string secretHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretHash);
        return new DeviceCredential(Guid.CreateVersion7(now), playerId, deviceId, secretHash, now);
    }

    public void MarkUsed(DateTimeOffset now) => LastUsedAt = now;
}
