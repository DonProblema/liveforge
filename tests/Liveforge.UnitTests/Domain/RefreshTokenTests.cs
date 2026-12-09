using Liveforge.Domain.Sessions;

namespace Liveforge.UnitTests.Domain;

public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly Guid PlayerId = Guid.CreateVersion7();

    [Fact]
    public void StartFamily_CreatesActiveTokenThatExpiresAfterLifetime()
    {
        var token = RefreshToken.StartFamily(PlayerId, "hash-1", Now, Lifetime);

        token.IsActive(Now).ShouldBeTrue();
        token.ExpiresAt.ShouldBe(Now + Lifetime);
        token.IsActive(Now + Lifetime).ShouldBeFalse();
    }

    [Fact]
    public void Rotate_WhenActive_RetiresTokenAndIssuesSuccessorInSameFamily()
    {
        var token = RefreshToken.StartFamily(PlayerId, "hash-1", Now, Lifetime);
        var later = Now.AddHours(1);

        var result = token.Rotate("hash-2", later, Lifetime);

        result.IsSuccess.ShouldBeTrue();
        var next = result.Value;
        next.FamilyId.ShouldBe(token.FamilyId);
        next.PlayerId.ShouldBe(PlayerId);
        next.ExpiresAt.ShouldBe(later + Lifetime);
        token.IsRevoked.ShouldBeTrue();
        token.RevocationReason.ShouldBe(RevocationReason.Rotated);
        token.ReplacedByTokenId.ShouldBe(next.Id);
    }

    [Fact]
    public void Rotate_WhenAlreadyRotated_Fails()
    {
        var token = RefreshToken.StartFamily(PlayerId, "hash-1", Now, Lifetime);
        token.Rotate("hash-2", Now, Lifetime);

        var replay = token.Rotate("hash-3", Now.AddMinutes(1), Lifetime);

        replay.IsSuccess.ShouldBeFalse();
        replay.Error.ShouldBe(SessionErrors.InvalidRefreshToken);
    }

    [Fact]
    public void Rotate_WhenExpired_FailsWithoutRevoking()
    {
        var token = RefreshToken.StartFamily(PlayerId, "hash-1", Now, Lifetime);

        var result = token.Rotate("hash-2", Now + Lifetime, Lifetime);

        result.IsSuccess.ShouldBeFalse();
        token.IsRevoked.ShouldBeFalse();
    }

    [Fact]
    public void Revoke_KeepsTheFirstReason()
    {
        var token = RefreshToken.StartFamily(PlayerId, "hash-1", Now, Lifetime);

        token.Revoke(Now, RevocationReason.LoggedOut);
        token.Revoke(Now.AddMinutes(5), RevocationReason.ReuseDetected);

        token.RevocationReason.ShouldBe(RevocationReason.LoggedOut);
        token.RevokedAt.ShouldBe(Now);
    }
}
