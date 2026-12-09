using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Players;
using Liveforge.Domain.Sessions;

namespace Liveforge.Application.Accounts;

public sealed record LoginPlayerCommand(string? Email, string? Password);

public sealed class LoginPlayerHandler(
    IPlayerRepository players,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    SessionTokenFactory sessions)
{
    // Verified when the email is unknown so that "no such account" takes as long as "wrong password".
    // Otherwise response times would reveal which emails are registered.
    private readonly Lazy<string> _dummyHash = new(() => passwordHasher.Hash("liveforge-timing-equaliser"));

    public async Task<Result<AuthTokens>> HandleAsync(LoginPlayerCommand command, CancellationToken cancellationToken)
    {
        var email = Email.Create(command.Email);
        if (!email.IsSuccess || string.IsNullOrEmpty(command.Password))
        {
            return SessionErrors.InvalidCredentials;
        }

        var player = await players.GetByEmailAsync(email.Value, cancellationToken);
        if (player?.PasswordHash is null)
        {
            passwordHasher.Verify(_dummyHash.Value, command.Password);
            return SessionErrors.InvalidCredentials;
        }

        var verification = passwordHasher.Verify(player.PasswordHash, command.Password);
        if (verification == PasswordVerification.Failed)
        {
            return SessionErrors.InvalidCredentials;
        }

        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            player.RehashPassword(passwordHasher.Hash(command.Password));
        }

        var tokens = sessions.StartSession(player);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return tokens;
    }
}
