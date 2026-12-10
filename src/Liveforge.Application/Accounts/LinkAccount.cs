using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Players;

namespace Liveforge.Application.Accounts;

public sealed record LinkAccountCommand(Guid PlayerId, string? Email, string? Password);

/// <summary>
/// Adds email and password to a guest account. The player keeps the same id, so leaderboard entries, wallet and
/// inventory stay with them, and the device credential keeps working.
/// </summary>
public sealed class LinkAccountHandler(
    IPlayerRepository players,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork)
{
    public async Task<Result<PlayerProfile>> HandleAsync(LinkAccountCommand command, CancellationToken cancellationToken)
    {
        var email = Email.Create(command.Email);
        if (!email.IsSuccess)
        {
            return email.Error;
        }

        var password = AccountErrors.ValidatePassword(command.Password);
        if (!password.IsSuccess)
        {
            return password.Error;
        }

        var player = await players.GetByIdAsync(command.PlayerId, cancellationToken);
        if (player is null)
        {
            return PlayerErrors.NotFound;
        }

        if (!player.IsGuest)
        {
            return PlayerErrors.AlreadyLinked;
        }

        if (await players.EmailExistsAsync(email.Value, cancellationToken))
        {
            return AccountErrors.EmailTaken;
        }

        var linked = player.LinkCredentials(email.Value, passwordHasher.Hash(command.Password!));
        if (!linked.IsSuccess)
        {
            return linked.Error;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return AccountErrors.EmailTaken;
        }

        return PlayerProfile.From(player);
    }
}
