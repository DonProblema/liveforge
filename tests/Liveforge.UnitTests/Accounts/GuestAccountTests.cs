using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Accounts;
using Liveforge.Domain.Common;
using Liveforge.Domain.Players;

namespace Liveforge.UnitTests.Accounts;

public sealed class GuestAccountTests
{
    private const string DeviceId = "3f2b8c1e-0a4d-4c6b-9e2f-7d8a1b5c6e90";

    private readonly AccountsTestContext _context = new();

    private Task<Result<GuestSession>> GuestLoginAsync(string? secret = null, string deviceId = DeviceId) =>
        _context.GuestLogin().HandleAsync(new GuestLoginCommand(deviceId, secret), CancellationToken.None);

    private Task<Result<PlayerProfile>> LinkAsync(Guid playerId, string email = "ana@example.com") =>
        _context.LinkAccount().HandleAsync(
            new LinkAccountCommand(playerId, email, "correct horse battery"), CancellationToken.None);

    [Fact]
    public async Task FirstGuestLogin_CreatesGuestAndReturnsDeviceSecretOnce()
    {
        var result = await GuestLoginAsync();

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsNewAccount.ShouldBeTrue();
        var guest = _context.Players.Items.ShouldHaveSingleItem();
        guest.IsGuest.ShouldBeTrue();
        guest.DisplayName.Value.ShouldStartWith("Guest-");
        var credential = _context.Devices.Items.ShouldHaveSingleItem();
        credential.SecretHash.ShouldBe(SecureTokens.Hash(result.Value.DeviceSecret!));
    }

    [Fact]
    public async Task GuestLogin_WithTheDeviceSecret_SignsIntoTheSameAccountWithoutANewSecret()
    {
        var first = (await GuestLoginAsync()).Value;
        _context.Clock.Advance(TimeSpan.FromDays(1));

        var second = await GuestLoginAsync(first.DeviceSecret);

        second.IsSuccess.ShouldBeTrue();
        second.Value.IsNewAccount.ShouldBeFalse();
        second.Value.Tokens.PlayerId.ShouldBe(first.Tokens.PlayerId);
        _context.Devices.Items.Single().LastUsedAt.ShouldBe(_context.Clock.GetUtcNow());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a-guessed-secret")]
    public async Task GuestLogin_ForAKnownDeviceWithoutTheRightSecret_Fails(string? secret)
    {
        await GuestLoginAsync();

        var result = await GuestLoginAsync(secret);

        result.Error.ShouldBe(AccountErrors.InvalidDeviceCredentials);
        _context.Players.Items.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GuestLogin_ForAnUnknownDeviceWithASecret_FailsInsteadOfCreatingANewAccount()
    {
        var result = await GuestLoginAsync("secret-from-a-wiped-server");

        result.Error.ShouldBe(AccountErrors.InvalidDeviceCredentials);
        _context.Players.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task GuestLogin_WhenAConcurrentFirstLoginWonTheRace_FailsWithConflict()
    {
        _context.UnitOfWork.FailNextCommitWith = new UniqueConstraintViolationException();

        (await GuestLoginAsync()).Error.ShouldBe(AccountErrors.DeviceAlreadyRegistered);
    }

    [Fact]
    public async Task GuestLogin_WithInvalidDeviceId_Fails()
    {
        (await GuestLoginAsync(deviceId: "bad id")).Error.ShouldBe(PlayerErrors.InvalidDeviceId);
    }

    [Fact]
    public async Task LinkAccount_UpgradesTheGuestAndAllowsEmailLogin()
    {
        var guest = (await GuestLoginAsync()).Value;

        var linked = await LinkAsync(guest.Tokens.PlayerId);

        linked.IsSuccess.ShouldBeTrue();
        linked.Value.IsGuest.ShouldBeFalse();
        linked.Value.Id.ShouldBe(guest.Tokens.PlayerId);
        var login = await _context.Login().HandleAsync(
            new LoginPlayerCommand("ana@example.com", "correct horse battery"), CancellationToken.None);
        login.Value.PlayerId.ShouldBe(guest.Tokens.PlayerId);
    }

    [Fact]
    public async Task LinkAccount_KeepsTheDeviceCredentialWorking()
    {
        var guest = (await GuestLoginAsync()).Value;
        await LinkAsync(guest.Tokens.PlayerId);

        (await GuestLoginAsync(guest.DeviceSecret)).Value.Tokens.PlayerId.ShouldBe(guest.Tokens.PlayerId);
    }

    [Fact]
    public async Task LinkAccount_WhenAlreadyLinked_Fails()
    {
        var guest = (await GuestLoginAsync()).Value;
        await LinkAsync(guest.Tokens.PlayerId);

        (await LinkAsync(guest.Tokens.PlayerId, "other@example.com")).Error.ShouldBe(PlayerErrors.AlreadyLinked);
    }

    [Fact]
    public async Task LinkAccount_WithAnEmailUsedByAnotherAccount_Fails()
    {
        await _context.RegisterAsync("ana@example.com");
        var guest = (await GuestLoginAsync()).Value;

        (await LinkAsync(guest.Tokens.PlayerId, "Ana@Example.com")).Error.ShouldBe(AccountErrors.EmailTaken);
        _context.Players.Items.Single(p => p.Id == guest.Tokens.PlayerId).IsGuest.ShouldBeTrue();
    }
}
