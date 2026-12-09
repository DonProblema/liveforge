using Liveforge.Infrastructure.Authentication;
using Microsoft.IdentityModel.Tokens;

namespace Liveforge.Api.Endpoints;

internal static class JwksEndpoints
{
    /// <summary>
    /// Publishes the public signing key (RFC 7517). Because tokens are signed with ES256, any service can
    /// validate them from this document alone; no shared secret has to be distributed.
    /// </summary>
    public static IEndpointRouteBuilder MapJwksEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/.well-known/jwks.json", (SigningKeyProvider keys) =>
                TypedResults.Ok(new JsonWebKeySet { Keys = { keys.PublicJsonWebKey } }))
            .WithTags("Auth")
            .WithSummary("Public keys used to verify access tokens")
            .CacheOutput(policy => policy.Expire(TimeSpan.FromMinutes(5)));

        return app;
    }
}
