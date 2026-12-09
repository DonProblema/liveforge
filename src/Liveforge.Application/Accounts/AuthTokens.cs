namespace Liveforge.Application.Accounts;

/// <summary>What a client receives after login, registration or refresh.</summary>
public sealed record AuthTokens(
    Guid PlayerId,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);
