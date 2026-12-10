using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Matches;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

public sealed record StartMatchRequest(string? Leaderboard);

/// <param name="Signature">
/// HMAC-SHA256 of <c>"{matchId:N}:{score}"</c> with the match's signing key, URL-safe Base64 without padding.
/// </param>
public sealed record SubmitResultRequest(long Score, string? Signature);

internal static class MatchEndpoints
{
    public static IEndpointRouteBuilder MapMatchEndpoints(this IEndpointRouteBuilder app)
    {
        var matches = app.MapGroup("/api/v1/matches")
            .WithTags("Matches")
            .RequireAuthorization();

        matches.MapPost("/", StartAsync)
            .WithSummary("Start a match on a leaderboard; returns the key to sign its result with")
            .RequirePlayerRateLimit("start-match", options => options.StartMatch)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        matches.MapPost("/{matchId:guid}/result", SubmitAsync)
            .WithSummary("Submit a match's signed result. Retrying the same result is safe and returns the same outcome (rank is live)")
            .RequirePlayerRateLimit("submit-score", options => options.SubmitScore)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<Results<Created<MatchStarted>, ProblemHttpResult>> StartAsync(
        StartMatchRequest request, HttpContext httpContext, StartMatchHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new StartMatchCommand(request.Leaderboard, httpContext.User.GetPlayerId()), cancellationToken);

        // No Location: a match has no resource of its own to fetch, only its result to submit.
        return result.IsSuccess ? TypedResults.Created((string?)null, result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<ScoreSubmitted>, ProblemHttpResult>> SubmitAsync(
        Guid matchId, SubmitResultRequest request, HttpContext httpContext, SubmitScoreHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new SubmitScoreCommand(matchId, httpContext.User.GetPlayerId(), request.Score, request.Signature), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }
}
