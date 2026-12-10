using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Accounts;
using Liveforge.Domain.Players;
using Liveforge.Domain.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Liveforge.UnitTests.Accounts;

/// <summary>In-memory wiring of the account use cases, so their rules can be tested without a database.</summary>
internal sealed class AccountsTestContext
{
    public AccountsTestContext()
    {
        Sessions = new SessionTokenFactory(
            new FakeAccessTokenIssuer(), RefreshTokens, Options.Create(new SessionOptions()), Clock);
    }

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

    public InMemoryPlayers Players { get; } = new();

    public InMemoryRefreshTokens RefreshTokens { get; } = new();

    public InMemoryDeviceCredentials Devices { get; } = new();

    public FakeUnitOfWork UnitOfWork { get; } = new();

    public FakePasswordHasher PasswordHasher { get; } = new();

    public SessionTokenFactory Sessions { get; }

    public RegisterPlayerHandler Register() => new(Players, PasswordHasher, UnitOfWork, Clock, Sessions);

    public LoginPlayerHandler Login() => new(Players, PasswordHasher, UnitOfWork, Sessions);

    public RefreshSessionHandler Refresh() =>
        new(RefreshTokens, Players, UnitOfWork, Clock, Sessions, NullLogger<RefreshSessionHandler>.Instance);

    public LogoutHandler Logout() => new(RefreshTokens, UnitOfWork, Clock);

    public GuestLoginHandler GuestLogin() => new(Players, Devices, UnitOfWork, Clock, Sessions);

    public LinkAccountHandler LinkAccount() => new(Players, PasswordHasher, UnitOfWork);

    public async Task<AuthTokens> RegisterAsync(string email = "ana@example.com", string password = "correct horse battery")
    {
        var result = await Register().HandleAsync(new RegisterPlayerCommand(email, password, "Ana"), CancellationToken.None);
        return result.Value;
    }
}

internal sealed class InMemoryPlayers : IPlayerRepository
{
    public List<Player> Items { get; } = [];

    public Task<Player?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(p => p.Id == id));

    public Task<Player?> GetByEmailAsync(Email email, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(p => p.Email == email));

    public Task<bool> EmailExistsAsync(Email email, CancellationToken cancellationToken) =>
        Task.FromResult(Items.Any(p => p.Email == email));

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(
            Items.Where(p => playerIds.Contains(p.Id)).ToDictionary(p => p.Id, p => p.DisplayName.Value));

    public void Add(Player player) => Items.Add(player);
}

internal sealed class InMemoryRefreshTokens : IRefreshTokenRepository
{
    public List<RefreshToken> Items { get; } = [];

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(t => t.TokenHash == tokenHash));

    public Task<IReadOnlyList<RefreshToken>> GetActiveInFamilyAsync(Guid familyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RefreshToken>>(Items.Where(t => t.FamilyId == familyId && !t.IsRevoked).ToList());

    public void Add(RefreshToken token) => Items.Add(token);
}

internal sealed class InMemoryDeviceCredentials : IDeviceCredentialRepository
{
    public List<DeviceCredential> Items { get; } = [];

    public Task<DeviceCredential?> GetByDeviceIdAsync(DeviceId deviceId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(d => d.DeviceId == deviceId));

    public void Add(DeviceCredential credential) => Items.Add(credential);
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int Commits { get; private set; }

    /// <summary>When set, the next commit throws it (simulates a database-level conflict).</summary>
    public Exception? FailNextCommitWith { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (FailNextCommitWith is { } exception)
        {
            FailNextCommitWith = null;
            throw exception;
        }

        Commits++;
        return Task.CompletedTask;
    }

    public int Discards { get; private set; }

    public void DiscardChanges() => Discards++;
}

internal sealed class FakePasswordHasher : IPasswordHasher
{
    public int Verifications { get; private set; }

    public string Hash(string password) => $"hashed:{password}";

    public PasswordVerification Verify(string passwordHash, string password)
    {
        Verifications++;
        return passwordHash == Hash(password) ? PasswordVerification.Success : PasswordVerification.Failed;
    }
}

internal sealed class FakeAccessTokenIssuer : IAccessTokenIssuer
{
    public AccessToken Issue(Player player, Guid sessionId) =>
        new($"access:{player.Id}:{sessionId}", DateTimeOffset.MaxValue);
}
