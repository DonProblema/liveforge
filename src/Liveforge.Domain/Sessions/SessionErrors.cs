using Liveforge.Domain.Common;

namespace Liveforge.Domain.Sessions;

public static class SessionErrors
{
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("auth.invalid_credentials", "The email or password is incorrect.");

    /// <summary>
    /// Unknown, expired, revoked or reused refresh token. All cases share one error on purpose: the client's only
    /// correct reaction is to log in again, and telling them apart would tell an attacker which stolen tokens
    /// are still worth trying.
    /// </summary>
    public static readonly Error InvalidRefreshToken =
        Error.Unauthorized("auth.invalid_refresh_token", "The session is no longer valid. Please log in again.");
}
