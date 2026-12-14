using Liveforge.Api.Common;
using Liveforge.Application.Presence;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

internal static class PresenceEndpoints
{
    public static IEndpointRouteBuilder MapPresenceEndpoints(this IEndpointRouteBuilder app)
    {
        var presence = app.MapGroup("/api/v1/presence").WithTags("Presence").RequireAuthorization();

        presence.MapGet("/lobby", GetLobbyAsync)
            .WithSummary("How many players are online, and a sample of who (most recently active first)")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        presence.MapGet("/", GetPresenceAsync)
            .WithSummary("Online status of up to 100 players: ?playerIds=…&playerIds=…")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<Results<Ok<LobbyView>, ProblemHttpResult>> GetLobbyAsync(
        GetLobbyHandler handler, CancellationToken cancellationToken, int size = GetLobbyHandler.DefaultSize)
    {
        var result = await handler.HandleAsync(size, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<IReadOnlyList<PlayerPresence>>, ProblemHttpResult>> GetPresenceAsync(
        Guid[]? playerIds, GetPresenceHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(playerIds ?? [], cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }
}
