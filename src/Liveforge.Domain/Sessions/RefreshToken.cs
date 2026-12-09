using Liveforge.Domain.Common;

namespace Liveforge.Domain.Sessions;

public enum RevocationReason
{
    /// <summary>Exchanged for a new token. Presenting it again means someone holds a copy of it.</summary>
    Rotated,
    LoggedOut,
    /// <summary>Another token of the same family was reused, so the whole session is considered compromised.</summary>
    ReuseDetected,
}

/// <summary>
/// One link in a refresh-token chain. Each refresh rotates the token: the presented one is retired and a
/// new one is issued in the same <see cref="FamilyId"/>. A family is one login session on one device.
/// Only a SHA-256 hash of the token is stored, so a database leak does not leak usable tokens.
/// </summary>
public sealed class RefreshToken
{
    private RefreshToken(Guid id, Guid playerId, Guid familyId, string tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Id = id;
        PlayerId = playerId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    // Required by EF Core for materialisation.
    private RefreshToken() => TokenHash = null!;

    public Guid Id { get; private set; }

    public Guid PlayerId { get; private set; }

    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public RevocationReason? RevocationReason { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public bool IsActive(DateTimeOffset now) => !IsRevoked && now < ExpiresAt;

    /// <summary>Starts a new session (token family), e.g. on login.</summary>
    public static RefreshToken StartFamily(Guid playerId, string tokenHash, DateTimeOffset now, TimeSpan lifetime) =>
        Create(playerId, Guid.CreateVersion7(now), tokenHash, now, lifetime);

    /// <summary>
    /// Exchanges this token for a new one in the same family.
    /// Fails if the token is revoked or expired. A revoked token being presented is a reuse: the caller must then
    /// revoke the whole family, because either the legitimate client or an attacker holds a stolen copy.
    /// </summary>
    public Result<RefreshToken> Rotate(string newTokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        if (!IsActive(now))
        {
            return SessionErrors.InvalidRefreshToken;
        }

        var next = Create(PlayerId, FamilyId, newTokenHash, now, lifetime);
        Retire(now, Sessions.RevocationReason.Rotated);
        ReplacedByTokenId = next.Id;
        return next;
    }

    public void Revoke(DateTimeOffset now, RevocationReason reason)
    {
        if (!IsRevoked)
        {
            Retire(now, reason);
        }
    }

    private void Retire(DateTimeOffset now, RevocationReason reason)
    {
        RevokedAt = now;
        RevocationReason = reason;
    }

    private static RefreshToken Create(Guid playerId, Guid familyId, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);

        return new RefreshToken(Guid.CreateVersion7(now), playerId, familyId, tokenHash, now, now + lifetime);
    }
}
