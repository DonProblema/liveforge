namespace Liveforge.Api.Common;

/// <summary>
/// Lets browser games (Unity WebGL builds hosted on itch.io, GitHub Pages or a studio site) call the API from another
/// origin. Off unless configured: origins are listed in <c>Cors:AllowedOrigins</c>; <c>Cors:AllowLocalhost</c> also
/// admits any <c>localhost</c> port, which is what Unity's "Build and Run" serves WebGL builds from.
/// </summary>
/// <remarks>
/// No credentials (cookies) are involved: the API authenticates with bearer tokens, so a page can only act as a
/// player whose token it already holds. The hubs need nothing here; browsers do not apply CORS to WebSockets.
/// </remarks>
internal static class CorsSetup
{
    public const string AllowedOriginsKey = "Cors:AllowedOrigins";
    public const string AllowLocalhostKey = "Cors:AllowLocalhost";

    /// <summary>Response headers the SDK reads: retry hints and the purchase replay flag.</summary>
    private static readonly string[] ExposedHeaders = ["Retry-After", "Idempotent-Replayed"];

    public static IServiceCollection AddLiveforgeCors(this IServiceCollection services, IConfiguration configuration)
    {
        var origins = (configuration.GetSection(AllowedOriginsKey).Get<string[]>() ?? [])
            .Select(origin => origin.TrimEnd('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowLocalhost = configuration.GetValue<bool>(AllowLocalhostKey);

        return services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .SetIsOriginAllowed(origin => origins.Contains(origin) || (allowLocalhost && IsLocalhost(origin)))
            .WithMethods(HttpMethods.Get, HttpMethods.Post, HttpMethods.Patch, HttpMethods.Delete)
            .WithHeaders("Authorization", "Content-Type", "Idempotency-Key")
            .WithExposedHeaders(ExposedHeaders)
            .SetPreflightMaxAge(TimeSpan.FromHours(1))));
    }

    private static bool IsLocalhost(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && (uri.IsLoopback || uri.Host == "localhost");

    /// <summary>Before authentication and rate limiting, so preflight requests are answered without either.</summary>
    public static WebApplication UseLiveforgeCors(this WebApplication app)
    {
        app.UseCors();
        return app;
    }
}
