using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Accounts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Liveforge.Api.Endpoints;

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);

public sealed record LoginRequest(string? Email, string? Password);

public sealed record RefreshRequest(string? RefreshToken);

public sealed record LogoutRequest(string? RefreshToken);

public sealed record GuestLoginRequest(string? DeviceId, string? DeviceSecret);

public sealed record LinkAccountRequest(string? Email, string? Password);

internal static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth")
            .WithTags("Auth")
            .RequireRateLimiting(RateLimitingSetup.AuthPolicy);

        auth.MapPost("/register", RegisterAsync)
            .WithSummary("Create an account with email and password")
            .RefusedWhenGuestsOnly()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/login", LoginAsync)
            .WithSummary("Log in with email and password")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/guest", GuestLoginAsync)
            .WithSummary("Sign in as a guest with a device id (creates the guest account on first use)")
            .WithDescription(
                "First call: send only deviceId; the response (201) contains a deviceSecret the client must store. " +
                "Later calls: send deviceId and deviceSecret (200).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/link", LinkAccountAsync)
            .WithSummary("Add email and password to the current guest account, keeping its progress")
            .RequireAuthorization()
            .RefusedWhenGuestsOnly()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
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

    private static async Task<Results<Created<GuestSession>, Ok<GuestSession>, ProblemHttpResult>> GuestLoginAsync(
        GuestLoginRequest request, GuestLoginHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new GuestLoginCommand(request.DeviceId, request.DeviceSecret), cancellationToken);

        if (!result.IsSuccess)
        {
            return (ProblemHttpResult)result.Error.ToProblem();
        }

        return result.Value.IsNewAccount
            ? TypedResults.Created(PlayerEndpoints.MePath, result.Value)
            : TypedResults.Ok(result.Value);
    }

    private static async Task<Results<Ok<PlayerProfile>, ProblemHttpResult>> LinkAccountAsync(
        LinkAccountRequest request, HttpContext httpContext, LinkAccountHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new LinkAccountCommand(httpContext.User.GetPlayerId(), request.Email, request.Password), cancellationToken);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : (ProblemHttpResult)result.Error.ToProblem();
    }

    private static async Task<NoContent> LogoutAsync(
        LogoutRequest request, HttpContext httpContext, LogoutHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new LogoutCommand(httpContext.User.GetPlayerId(), request.RefreshToken), cancellationToken);
        return TypedResults.NoContent();
    }
}
