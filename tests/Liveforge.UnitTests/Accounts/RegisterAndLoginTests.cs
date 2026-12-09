using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Accounts;
using Liveforge.Domain.Players;
using Liveforge.Domain.Sessions;

namespace Liveforge.UnitTests.Accounts;

public sealed class RegisterAndLoginTests
{
    private readonly AccountsTestContext _context = new();

    [Fact]
    public async Task Register_WithValidData_CreatesPlayerAndStartsSession()
    {
        var tokens = await _context.RegisterAsync();

        var player = _context.Players.Items.ShouldHaveSingleItem();
        player.Id.ShouldBe(tokens.PlayerId);
        player.PasswordHash.ShouldBe("hashed:correct horse battery");
        _context.RefreshTokens.Items.ShouldHaveSingleItem().PlayerId.ShouldBe(player.Id);
        tokens.RefreshToken.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Register_StoresOnlyTheHashOfTheRefreshToken()
    {
        var tokens = await _context.RegisterAsync();

        var stored = _context.RefreshTokens.Items.ShouldHaveSingleItem();
        stored.TokenHash.ShouldNotBe(tokens.RefreshToken);
        stored.TokenHash.ShouldBe(SessionTokenFactory.Hash(tokens.RefreshToken));
    }

    [Fact]
    public async Task Register_WithTakenEmail_FailsWithEmailTaken()
    {
        await _context.RegisterAsync("ana@example.com");

        var result = await _context.Register().HandleAsync(
            new RegisterPlayerCommand("ANA@example.com", "another password", "Ana2"), CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.EmailTaken);
    }

    [Fact]
    public async Task Register_WhenUniqueIndexRejectsARacingInsert_FailsWithEmailTaken()
    {
        _context.UnitOfWork.FailNextCommitWith = new UniqueConstraintViolationException();

        var result = await _context.Register().HandleAsync(
            new RegisterPlayerCommand("ana@example.com", "correct horse battery", "Ana"), CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.EmailTaken);
    }

    [Theory]
    [InlineData("short")]
    [InlineData(null)]
    public async Task Register_WithInvalidPassword_Fails(string? password)
    {
        var result = await _context.Register().HandleAsync(
            new RegisterPlayerCommand("ana@example.com", password, "Ana"), CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.InvalidPassword);
        _context.Players.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Register_WithInvalidDisplayName_Fails()
    {
        var result = await _context.Register().HandleAsync(
            new RegisterPlayerCommand("ana@example.com", "correct horse battery", "x"), CancellationToken.None);

        result.Error.ShouldBe(PlayerErrors.InvalidDisplayName);
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_StartsANewSession()
    {
        var registration = await _context.RegisterAsync();

        var result = await _context.Login().HandleAsync(
            new LoginPlayerCommand("Ana@Example.com", "correct horse battery"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.PlayerId.ShouldBe(registration.PlayerId);
        _context.RefreshTokens.Items.Select(t => t.FamilyId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task Login_WithWrongPassword_FailsWithInvalidCredentials()
    {
        await _context.RegisterAsync();

        var result = await _context.Login().HandleAsync(
            new LoginPlayerCommand("ana@example.com", "wrong password"), CancellationToken.None);

        result.Error.ShouldBe(SessionErrors.InvalidCredentials);
    }

    [Fact]
    public async Task Login_WithUnknownEmail_StillVerifiesAHashAndFailsTheSameWay()
    {
        var result = await _context.Login().HandleAsync(
            new LoginPlayerCommand("nobody@example.com", "whatever password"), CancellationToken.None);

        result.Error.ShouldBe(SessionErrors.InvalidCredentials);
        _context.PasswordHasher.Verifications.ShouldBe(1);
    }
}
