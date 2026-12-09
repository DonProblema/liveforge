using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Players;

namespace Liveforge.Application.Accounts;

public sealed record RegisterPlayerCommand(string? Email, string? Password, string? DisplayName);

public sealed class RegisterPlayerHandler(
    IPlayerRepository players,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    SessionTokenFactory sessions)
{
    public async Task<Result<AuthTokens>> HandleAsync(RegisterPlayerCommand command, CancellationToken cancellationToken)
    {
        var email = Email.Create(command.Email);
        if (!email.IsSuccess)
        {
            return email.Error;
        }

        var displayName = DisplayName.Create(command.DisplayName);
        if (!displayName.IsSuccess)
        {
            return displayName.Error;
        }

        var password = AccountErrors.ValidatePassword(command.Password);
        if (!password.IsSuccess)
        {
            return password.Error;
        }

        // Fast path for the common case. The unique index is still the real guard against races.
        if (await players.EmailExistsAsync(email.Value, cancellationToken))
        {
            return AccountErrors.EmailTaken;
        }

        var player = Player.Register(
            email.Value, passwordHasher.Hash(command.Password!), displayName.Value, timeProvider.GetUtcNow());
        players.Add(player);
        var tokens = sessions.StartSession(player);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return AccountErrors.EmailTaken;
        }

        return tokens;
    }
}
