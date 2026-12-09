using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Accounts;
using Liveforge.Domain.Common;
using Liveforge.Domain.Sessions;

namespace Liveforge.UnitTests.Accounts;

public sealed class RefreshAndLogoutTests
{
    private readonly AccountsTestContext _context = new();

    private Task<Result<AuthTokens>> RefreshAsync(string token) =>
        _context.Refresh().HandleAsync(new RefreshSessionCommand(token), CancellationToken.None);

    [Fact]
    public async Task Refresh_WithActiveToken_RotatesIt()
    {
        var login = await _context.RegisterAsync();
        _context.Clock.Advance(TimeSpan.FromHours(1));

        var result = await RefreshAsync(login.RefreshToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.RefreshToken.ShouldNotBe(login.RefreshToken);
        var original = _context.RefreshTokens.Items[0];
        original.RevocationReason.ShouldBe(RevocationReason.Rotated);
        _context.RefreshTokens.Items[1].FamilyId.ShouldBe(original.FamilyId);
    }

    [Fact]
    public async Task Refresh_WithReusedToken_RevokesTheWholeSession()
    {
        var login = await _context.RegisterAsync();
        var rotated = (await RefreshAsync(login.RefreshToken)).Value;

        // An attacker replays the original (already rotated) token.
        var replay = await RefreshAsync(login.RefreshToken);

        replay.Error.ShouldBe(SessionErrors.InvalidRefreshToken);
        _context.RefreshTokens.Items.ShouldAllBe(t => t.IsRevoked);
        _context.RefreshTokens.Items[1].RevocationReason.ShouldBe(RevocationReason.ReuseDetected);

        // ...and the legitimate client's newest token no longer works either.
        (await RefreshAsync(rotated.RefreshToken)).IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task Refresh_ReuseInOneSession_DoesNotAffectOtherSessions()
    {
        var phone = await _context.RegisterAsync();
        var pc = (await _context.Login().HandleAsync(
            new LoginPlayerCommand("ana@example.com", "correct horse battery"), CancellationToken.None)).Value;
        await RefreshAsync(phone.RefreshToken);

        await RefreshAsync(phone.RefreshToken);

        (await RefreshAsync(pc.RefreshToken)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Refresh_WhenExpired_Fails()
    {
        var login = await _context.RegisterAsync();
        _context.Clock.Advance(new SessionOptions().RefreshTokenLifetime);

        (await RefreshAsync(login.RefreshToken)).Error.ShouldBe(SessionErrors.InvalidRefreshToken);
    }

    [Fact]
    public async Task Refresh_WhenLosingAConcurrentRace_FailsWithoutRevokingTheSession()
    {
        var login = await _context.RegisterAsync();
        _context.UnitOfWork.FailNextCommitWith = new ConcurrencyConflictException();

        var result = await RefreshAsync(login.RefreshToken);

        result.Error.ShouldBe(SessionErrors.InvalidRefreshToken);
        _context.RefreshTokens.Items.ShouldNotContain(t => t.RevocationReason == RevocationReason.ReuseDetected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-real-token")]
    public async Task Refresh_WithUnknownToken_Fails(string token)
    {
        (await RefreshAsync(token)).Error.ShouldBe(SessionErrors.InvalidRefreshToken);
    }

    [Fact]
    public async Task Logout_RevokesTheSession()
    {
        var login = await _context.RegisterAsync();

        await _context.Logout().HandleAsync(new LogoutCommand(login.PlayerId, login.RefreshToken), CancellationToken.None);

        _context.RefreshTokens.Items.ShouldHaveSingleItem().RevocationReason.ShouldBe(RevocationReason.LoggedOut);
        (await RefreshAsync(login.RefreshToken)).IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task Logout_WithAnotherPlayersToken_DoesNothing()
    {
        var victim = await _context.RegisterAsync();

        await _context.Logout().HandleAsync(new LogoutCommand(Guid.CreateVersion7(), victim.RefreshToken), CancellationToken.None);

        _context.RefreshTokens.Items.ShouldHaveSingleItem().IsRevoked.ShouldBeFalse();
    }
}
