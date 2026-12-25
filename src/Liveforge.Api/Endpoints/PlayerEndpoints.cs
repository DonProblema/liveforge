using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Accounts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

/// <summary>Partial update: omitted (null) fields are left unchanged.</summary>
public sealed record UpdateProfileRequest(string? DisplayName, string? AvatarId);

internal static class PlayerEndpoints
{
    public const string MePath = "/api/v1/players/me";

    public static IEndpointRouteBuilder MapPlayerEndpoints(this IEndpointRouteBuilder app)
    {
        var players = app.MapGroup("/api/v1/players")
            .WithTags("Players")
            .RequireAuthorization();

        players.MapGet("/me", GetMeAsync)
            .WithSummary("Get the authenticated player's profile");

        players.MapPatch("/me", UpdateMeAsync)
            .WithSummary("Update display name and/or avatar")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<Results<Ok<PlayerProfile>, ProblemHttpResult>> GetMeAsync(
        HttpContext httpContext, GetPlayerProfileHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<PlayerProfile>, ProblemHttpResult>> UpdateMeAsync(
        UpdateProfileRequest request, HttpContext httpContext, UpdatePlayerProfileHandler handler, CancellationToken cancellationToken)
    {
        // Avatars come from a fixed set; a name is free text that every visitor would see.
        if (request.DisplayName is not null && GuestsOnly.IsOn(httpContext))
        {
            return (ProblemHttpResult)AccountErrors.GuestsOnly.ToProblem();
        }

        var result = await handler.HandleAsync(
            new UpdatePlayerProfileCommand(httpContext.User.GetPlayerId(), request.DisplayName, request.AvatarId),
            cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }
}
