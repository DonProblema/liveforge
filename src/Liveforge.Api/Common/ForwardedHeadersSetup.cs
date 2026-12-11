using Microsoft.AspNetCore.HttpOverrides;

namespace Liveforge.Api.Common;

/// <summary>
/// Trusts the client IP and scheme that a reverse proxy in front of the API reports (Azure Container Apps ingress in
/// production). Without it every request appears to come from the proxy, so the per-IP auth rate limit would be one
/// shared bucket for all players.
/// </summary>
/// <remarks>
/// Opt-in (<c>ForwardedHeaders:Enabled</c>) because it is only safe when a proxy always sits in front: an API reached
/// directly would let any client choose its own IP with <c>X-Forwarded-For</c> and dodge the rate limit.
/// </remarks>
internal static class ForwardedHeadersSetup
{
    public const string EnabledKey = "ForwardedHeaders:Enabled";

    public static IServiceCollection AddLiveforgeForwardedHeaders(this IServiceCollection services) =>
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            // Only the last hop, the entry our own ingress appended. Anything to its left was sent by the client.
            options.ForwardLimit = 1;

            // The ingress has no fixed address to allow-list; the network only lets traffic in through it.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

    /// <summary>Must run first, so that everything after it (rate limiting, logs, redirects) sees the real client.</summary>
    public static WebApplication UseLiveforgeForwardedHeaders(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>(EnabledKey))
        {
            app.UseForwardedHeaders();
        }

        return app;
    }
}
