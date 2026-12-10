using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Players;
using Liveforge.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace Liveforge.Application.Accounts;

/// <summary>Creates the access + refresh token pair for a player.</summary>
public sealed class SessionTokenFactory(
    IAccessTokenIssuer accessTokenIssuer,
    IRefreshTokenRepository refreshTokens,
    IOptions<SessionOptions> options,
    TimeProvider timeProvider)
{
    private TimeSpan RefreshTokenLifetime => options.Value.RefreshTokenLifetime;

    /// <summary>Starts a new session (token family). The caller commits the unit of work.</summary>
    public AuthTokens StartSession(Player player)
    {
        var rawToken = SecureTokens.Generate();
        var refreshToken = RefreshToken.StartFamily(player.Id, SecureTokens.Hash(rawToken), timeProvider.GetUtcNow(), RefreshTokenLifetime);
        refreshTokens.Add(refreshToken);

        return BuildTokens(player, refreshToken, rawToken);
    }

    /// <summary>Rotates <paramref name="current"/>. The caller commits the unit of work.</summary>
    public Result<AuthTokens> Rotate(Player player, RefreshToken current)
    {
        var rawToken = SecureTokens.Generate();
        var rotation = current.Rotate(SecureTokens.Hash(rawToken), timeProvider.GetUtcNow(), RefreshTokenLifetime);
        if (!rotation.IsSuccess)
        {
            return rotation.Error;
        }

        refreshTokens.Add(rotation.Value);
        return BuildTokens(player, rotation.Value, rawToken);
    }

    private AuthTokens BuildTokens(Player player, RefreshToken refreshToken, string rawToken)
    {
        var accessToken = accessTokenIssuer.Issue(player, refreshToken.FamilyId);
        return new AuthTokens(player.Id, accessToken.Token, accessToken.ExpiresAt, rawToken, refreshToken.ExpiresAt);
    }
}
