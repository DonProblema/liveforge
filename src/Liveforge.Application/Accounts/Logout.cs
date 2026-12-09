using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Sessions;

namespace Liveforge.Application.Accounts;

public sealed record LogoutCommand(Guid PlayerId, string? RefreshToken);

/// <summary>Ends the session the refresh token belongs to. Idempotent: logging out twice is not an error.</summary>
public sealed class LogoutHandler(
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task HandleAsync(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            return;
        }

        var token = await refreshTokens.GetByHashAsync(SessionTokenFactory.Hash(command.RefreshToken), cancellationToken);

        // A player can only end their own sessions.
        if (token is null || token.PlayerId != command.PlayerId)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        foreach (var active in await refreshTokens.GetActiveInFamilyAsync(token.FamilyId, cancellationToken))
        {
            active.Revoke(now, RevocationReason.LoggedOut);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Raced with a refresh of the same session: the client is logging out anyway.
        }
    }
}
