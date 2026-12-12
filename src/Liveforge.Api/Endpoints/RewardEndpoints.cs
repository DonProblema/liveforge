using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Rewards;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

internal static class RewardEndpoints
{
    public static IEndpointRouteBuilder MapRewardEndpoints(this IEndpointRouteBuilder app)
    {
        var rewards = app.MapGroup("/api/v1/rewards").WithTags("Rewards").RequireAuthorization();

        rewards.MapGet("/daily", GetDailyStatusAsync)
            .WithSummary("Daily login streak, whether today's reward was claimed, and what the next claim pays");

        rewards.MapPost("/daily/claim", ClaimDailyAsync)
            .WithSummary("Claim today's daily reward (UTC days). Safe to retry: a second claim the same day returns the first, unpaid")
            .RequirePlayerRateLimit("claim-reward", options => options.ClaimReward)
            .ProducesProblem(StatusCodes.Status409Conflict);

        rewards.MapGet("/", ListPendingAsync)
            .WithSummary("Reward inbox: unclaimed rewards such as end-of-season prizes, oldest first");

        rewards.MapPost("/{rewardId:guid}/claim", ClaimAsync)
            .WithSummary("Claim a reward from the inbox into the wallet. Safe to retry: it pays once")
            .RequirePlayerRateLimit("claim-reward", options => options.ClaimReward)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<Ok<DailyRewardStatus>> GetDailyStatusAsync(
        HttpContext httpContext, GetDailyRewardStatusHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken));

    private static async Task<Results<Ok<DailyClaim>, ProblemHttpResult>> ClaimDailyAsync(
        HttpContext httpContext, ClaimDailyRewardHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken);
        if (!result.IsSuccess)
        {
            return (ProblemHttpResult)result.Error.ToProblem();
        }

        FlagReplay(httpContext, result.Value.Reward);
        return TypedResults.Ok(result.Value);
    }

    private static async Task<Ok<IReadOnlyList<RewardView>>> ListPendingAsync(
        HttpContext httpContext, ListPendingRewardsHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken));

    private static async Task<Results<Ok<RewardClaim>, ProblemHttpResult>> ClaimAsync(
        Guid rewardId, HttpContext httpContext, ClaimRewardHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(httpContext.User.GetPlayerId(), rewardId, cancellationToken);
        if (!result.IsSuccess)
        {
            return (ProblemHttpResult)result.Error.ToProblem();
        }

        FlagReplay(httpContext, result.Value);
        return TypedResults.Ok(result.Value);
    }

    /// <summary>Same convention as purchases: a repeat gets the original answer, flagged as paying nothing new.</summary>
    private static void FlagReplay(HttpContext httpContext, RewardClaim claim)
    {
        if (!claim.ClaimedNow)
        {
            httpContext.Response.Headers[EconomyEndpoints.ReplayedHeader] = "true";
        }
    }
}
