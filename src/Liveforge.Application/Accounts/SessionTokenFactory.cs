using System.Buffers.Text;
using System.Security.Cryptography;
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
    private const int RefreshTokenBytes = 32;

    private TimeSpan RefreshTokenLifetime => options.Value.RefreshTokenLifetime;

    /// <summary>Starts a new session (token family). The caller commits the unit of work.</summary>
    public AuthTokens StartSession(Player player)
    {
        var rawToken = GenerateRawToken();
        var refreshToken = RefreshToken.StartFamily(player.Id, Hash(rawToken), timeProvider.GetUtcNow(), RefreshTokenLifetime);
        refreshTokens.Add(refreshToken);

        return BuildTokens(player, refreshToken, rawToken);
    }

    /// <summary>Rotates <paramref name="current"/>. The caller commits the unit of work.</summary>
    public Result<AuthTokens> Rotate(Player player, RefreshToken current)
    {
        var rawToken = GenerateRawToken();
        var rotation = current.Rotate(Hash(rawToken), timeProvider.GetUtcNow(), RefreshTokenLifetime);
        if (!rotation.IsSuccess)
        {
            return rotation.Error;
        }

        refreshTokens.Add(rotation.Value);
        return BuildTokens(player, rotation.Value, rawToken);
    }

    /// <summary>
    /// SHA-256 is appropriate here (unlike for passwords): the token is 256 bits of randomness,
    /// so there is nothing to brute-force and a fast hash keeps lookups cheap.
    /// </summary>
    public static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));

    private AuthTokens BuildTokens(Player player, RefreshToken refreshToken, string rawToken)
    {
        var accessToken = accessTokenIssuer.Issue(player, refreshToken.FamilyId);
        return new AuthTokens(player.Id, accessToken.Token, accessToken.ExpiresAt, rawToken, refreshToken.ExpiresAt);
    }

    private static string GenerateRawToken() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(RefreshTokenBytes));
}
