using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Leaderboards;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

internal static class LeaderboardEndpoints
{
    /// <summary>
    /// Short enough that players perceive the top as live, long enough to absorb bursts: under load most
    /// requests for the same top are served from memory without touching Redis.
    /// </summary>
    private static readonly TimeSpan TopCacheDuration = TimeSpan.FromSeconds(2);

    public static IEndpointRouteBuilder MapLeaderboardEndpoints(this IEndpointRouteBuilder app)
    {
        var leaderboards = app.MapGroup("/api/v1/leaderboards").WithTags("Leaderboards");

        leaderboards.MapGet("/", ListAsync)
            .WithSummary("List leaderboards (one per game mode) and when their current season ends");

        leaderboards.MapGet("/{key}", GetTopAsync)
            .WithSummary("Top players of the current season, or of a past one with ?season=N")
            .CacheOutput(policy => policy.Expire(TopCacheDuration).SetVaryByRouteValue("key").SetVaryByQuery("top", "season"))
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        leaderboards.MapGet("/{key}/me", GetMyStandingAsync)
            .WithSummary("The authenticated player's rank and the players around them (±range)")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<IReadOnlyList<LeaderboardSummary>>> ListAsync(
        ListLeaderboardsHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(cancellationToken));

    private static async Task<Results<Ok<LeaderboardPage>, ProblemHttpResult>> GetTopAsync(
        string key, GetLeaderboardHandler handler, CancellationToken cancellationToken,
        int top = LeaderboardQueryLimits.DefaultTop, int? season = null)
    {
        var result = await handler.HandleAsync(new GetLeaderboardQuery(key, top, season), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<PlayerStanding>, ProblemHttpResult>> GetMyStandingAsync(
        string key, HttpContext httpContext, GetPlayerStandingHandler handler, CancellationToken cancellationToken,
        int range = LeaderboardQueryLimits.DefaultRange, int? season = null)
    {
        var result = await handler.HandleAsync(
            new GetPlayerStandingQuery(key, httpContext.User.GetPlayerId(), range, season), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }
}
