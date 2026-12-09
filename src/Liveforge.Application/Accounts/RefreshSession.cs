using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Sessions;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Accounts;

public sealed record RefreshSessionCommand(string? RefreshToken);

public sealed partial class RefreshSessionHandler(
    IRefreshTokenRepository refreshTokens,
    IPlayerRepository players,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    SessionTokenFactory sessions,
    ILogger<RefreshSessionHandler> logger)
{
    public async Task<Result<AuthTokens>> HandleAsync(RefreshSessionCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            return SessionErrors.InvalidRefreshToken;
        }

        var current = await refreshTokens.GetByHashAsync(SessionTokenFactory.Hash(command.RefreshToken), cancellationToken);
        if (current is null)
        {
            return SessionErrors.InvalidRefreshToken;
        }

        if (current.IsRevoked)
        {
            await RevokeFamilyAsync(current, cancellationToken);
            return SessionErrors.InvalidRefreshToken;
        }

        var player = await players.GetByIdAsync(current.PlayerId, cancellationToken);
        if (player is null)
        {
            return SessionErrors.InvalidRefreshToken;
        }

        var rotation = sessions.Rotate(player, current);
        if (!rotation.IsSuccess)
        {
            return rotation.Error;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Two requests raced with the same token (typically a client retry). Exactly one wins the
            // optimistic-concurrency check; the loser is rejected without revoking the session.
            return SessionErrors.InvalidRefreshToken;
        }

        return rotation.Value;
    }

    /// <summary>
    /// A retired token came back: either the client or an attacker holds a copy. We cannot tell which,
    /// so the whole session is revoked and both must log in again.
    /// </summary>
    private async Task RevokeFamilyAsync(RefreshToken reused, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        foreach (var token in await refreshTokens.GetActiveInFamilyAsync(reused.FamilyId, cancellationToken))
        {
            token.Revoke(now, RevocationReason.ReuseDetected);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A concurrent request already changed the family; the reuse is still rejected.
        }

        LogReuseDetected(logger, reused.PlayerId, reused.FamilyId);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Refresh token reuse detected for player {PlayerId}; session {SessionId} revoked")]
    private static partial void LogReuseDetected(ILogger logger, Guid playerId, Guid sessionId);
}
