using Liveforge.Domain.Players;

namespace Liveforge.Application.Abstractions.Authentication;

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Issues short-lived, self-contained access tokens (JWT) that the API validates without a database hit.</summary>
public interface IAccessTokenIssuer
{
    /// <param name="player">The authenticated player.</param>
    /// <param name="sessionId">The refresh-token family, emitted as the <c>sid</c> claim.</param>
    AccessToken Issue(Player player, Guid sessionId);
}
