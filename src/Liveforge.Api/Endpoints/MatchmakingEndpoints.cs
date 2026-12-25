using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Matches;
using Liveforge.Application.Matchmaking;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

public sealed record FindOpponentRequest(string? Leaderboard);

internal static class MatchmakingEndpoints
{
    public static IEndpointRouteBuilder MapMatchmakingEndpoints(this IEndpointRouteBuilder app)
    {
        var ticket = app.MapGroup("/api/v1/matchmaking/ticket").WithTags("Matchmaking").RequireAuthorization();

        ticket.MapPost("/", FindOpponentAsync)
            .WithSummary("Look for an opponent of my level in a mode. Joining again continues the same search")
            .RequirePlayerRateLimit("find-opponent", options => options.FindOpponent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ticket.MapGet("/", GetTicketAsync)
            .WithSummary("How my search is going. Poll it every ~5 s: a search nobody asks about is dropped")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ticket.MapDelete("/", CancelAsync)
            .WithSummary("Stop searching. Too late (409) once an opponent was found")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        var duels = app.MapGroup("/api/v1/duels").WithTags("Matchmaking").RequireAuthorization();

        duels.MapGet("/{duelId:guid}", GetDuelAsync)
            .WithSummary("A duel of mine; scores, result and rating changes appear once it is settled")
            .ProducesProblem(StatusCodes.Status404NotFound);

        duels.MapPost("/{duelId:guid}/start", StartDuelAsync)
            .WithSummary("Start my one attempt; submit its result like any match. Starting again returns the same match")
            .RequirePlayerRateLimit("start-match", options => options.StartMatch)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        duels.MapPost("/{duelId:guid}/forfeit", ForfeitDuelAsync)
            .WithSummary("Give up a duel, started or not, so my opponent does not wait for me. Giving up twice is fine")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapGet("/api/v1/players/me/ratings", ListRatingsAsync)
            .WithTags("Matchmaking")
            .WithSummary("My rating in each mode where I have finished a duel")
            .RequireAuthorization();

        return app;
    }

    private static async Task<Results<Ok<TicketView>, ProblemHttpResult>> FindOpponentAsync(
        FindOpponentRequest request, HttpContext httpContext, FindOpponentHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new FindOpponentCommand(request.Leaderboard, httpContext.User.GetPlayerId()), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<TicketView>, ProblemHttpResult>> GetTicketAsync(
        HttpContext httpContext, GetTicketHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CancelAsync(
        HttpContext httpContext, CancelSearchHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<DuelView>, ProblemHttpResult>> GetDuelAsync(
        Guid duelId, HttpContext httpContext, GetDuelHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(duelId, httpContext.User.GetPlayerId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<MatchStarted>, ProblemHttpResult>> StartDuelAsync(
        Guid duelId, HttpContext httpContext, StartDuelHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new StartDuelCommand(duelId, httpContext.User.GetPlayerId()), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<DuelView>, ProblemHttpResult>> ForfeitDuelAsync(
        Guid duelId, HttpContext httpContext, ForfeitDuelHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new ForfeitDuelCommand(duelId, httpContext.User.GetPlayerId()), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Ok<IReadOnlyList<RatingView>>> ListRatingsAsync(
        HttpContext httpContext, ListRatingsHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken));
}
