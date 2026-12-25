using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Liveforge.Api.Authentication;
using Liveforge.Application.Abstractions.RateLimiting;
using Microsoft.Extensions.Options;

namespace Liveforge.Api.Common;

internal sealed class PlayerRateLimitPolicyOptions
{
    /// <summary>Requests allowed at once, before the steady rate applies.</summary>
    [Range(1, 1_000)]
    public int Burst { get; set; }

    [Range(1, 60_000)]
    public int PermitsPerMinute { get; set; }

    public PlayerRateLimitPolicy ToPolicy(string name) => new(name, Burst, TimeSpan.FromMinutes(1) / PermitsPerMinute);
}

/// <summary>
/// Per-player limits for gameplay endpoints. A real match takes at least the mode's minimum duration, so an honest
/// player needs a few per minute; these leave room for that and stop scripted floods.
/// </summary>
internal sealed class PlayerRateLimitOptions
{
    public const string SectionName = "RateLimiting:Players";

    public PlayerRateLimitPolicyOptions StartMatch { get; set; } = new() { Burst = 5, PermitsPerMinute = 20 };

    public PlayerRateLimitPolicyOptions SubmitScore { get; set; } = new() { Burst = 5, PermitsPerMinute = 20 };

    /// <summary>Joining the queue only; polling a search is not limited here.</summary>
    public PlayerRateLimitPolicyOptions FindOpponent { get; set; } = new() { Burst = 10, PermitsPerMinute = 30 };

    public PlayerRateLimitPolicyOptions Purchase { get; set; } = new() { Burst = 10, PermitsPerMinute = 30 };

    public PlayerRateLimitPolicyOptions ClaimReward { get; set; } = new() { Burst = 10, PermitsPerMinute = 30 };
}

/// <summary>
/// Endpoint filter for the Redis-backed per-player limiter. Unlike ASP.NET Core's built-in limiters, which keep
/// their counters in each instance's memory, the limit holds across all API instances.
/// </summary>
internal static class PlayerRateLimiting
{
    public const string RateLimitedCode = "rate_limited";

    public static IServiceCollection AddPlayerRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<PlayerRateLimitOptions>()
            .BindConfiguration(PlayerRateLimitOptions.SectionName)
            .Validate(
                options => IsValid(options.StartMatch) && IsValid(options.SubmitScore) && IsValid(options.FindOpponent)
                    && IsValid(options.Purchase) && IsValid(options.ClaimReward),
                "Player rate limits need Burst 1-1000 and PermitsPerMinute 1-60000.")
            .ValidateOnStart();

        return services;
    }

    public static RouteHandlerBuilder RequirePlayerRateLimit(
        this RouteHandlerBuilder builder, string policyName, Func<PlayerRateLimitOptions, PlayerRateLimitPolicyOptions> select) =>
        builder
            .AddEndpointFilter(async (context, next) =>
            {
                var httpContext = context.HttpContext;
                var options = httpContext.RequestServices.GetRequiredService<IOptions<PlayerRateLimitOptions>>().Value;
                var limiter = httpContext.RequestServices.GetRequiredService<IPlayerRateLimiter>();

                var decision = await limiter.TryAcquireAsync(
                    select(options).ToPolicy(policyName), httpContext.User.GetPlayerId(), httpContext.RequestAborted);

                if (decision.IsAllowed)
                {
                    return await next(context);
                }

                httpContext.Response.Headers.RetryAfter =
                    Math.Max(1, (int)Math.Ceiling(decision.RetryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

                return TypedResults.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too many requests",
                    detail: "Slow down: try again after the time in the Retry-After header.",
                    extensions: new Dictionary<string, object?> { ["code"] = RateLimitedCode });
            })
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

    private static bool IsValid(PlayerRateLimitPolicyOptions policy) =>
        Validator.TryValidateObject(policy, new ValidationContext(policy), null, validateAllProperties: true);
}
