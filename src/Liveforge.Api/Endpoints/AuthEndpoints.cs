using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Accounts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);

public sealed record LoginRequest(string? Email, string? Password);

public sealed record RefreshRequest(string? RefreshToken);

public sealed record LogoutRequest(string? RefreshToken);

internal static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth")
            .WithTags("Auth")
            .RequireRateLimiting(RateLimitingSetup.AuthPolicy);

        auth.MapPost("/register", RegisterAsync)
            .WithSummary("Create an account with email and password")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/login", LoginAsync)
            .WithSummary("Log in with email and password")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/refresh", RefreshAsync)
            .WithSummary("Exchange a refresh token for a new token pair (the old refresh token stops working)")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/logout", LogoutAsync)
            .WithSummary("End the session the refresh token belongs to")
            .RequireAuthorization();

        return app;
    }

    private static async Task<Results<Created<AuthTokens>, ProblemHttpResult>> RegisterAsync(
        RegisterRequest request, RegisterPlayerHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new RegisterPlayerCommand(request.Email, request.Password, request.DisplayName), cancellationToken);

        return result.IsSuccess
            ? TypedResults.Created(PlayerEndpoints.MePath, result.Value)
            : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<AuthTokens>, ProblemHttpResult>> LoginAsync(
        LoginRequest request, LoginPlayerHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new LoginPlayerCommand(request.Email, request.Password), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<Results<Ok<AuthTokens>, ProblemHttpResult>> RefreshAsync(
        RefreshRequest request, RefreshSessionHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new RefreshSessionCommand(request.RefreshToken), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<NoContent> LogoutAsync(
        LogoutRequest request, HttpContext httpContext, LogoutHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new LogoutCommand(httpContext.User.GetPlayerId(), request.RefreshToken), cancellationToken);
        return TypedResults.NoContent();
    }
}
