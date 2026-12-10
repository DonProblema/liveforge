using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Application.Economy;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Liveforge.Api.Endpoints;

public sealed record PurchaseRequest(string? Sku);

internal static class EconomyEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>Set on a response that replays an earlier purchase instead of making a new one.</summary>
    public const string ReplayedHeader = "Idempotent-Replayed";

    public static IEndpointRouteBuilder MapEconomyEndpoints(this IEndpointRouteBuilder app)
    {
        var store = app.MapGroup("/api/v1/store").WithTags("Store");

        store.MapGet("/offers", ListOffersAsync)
            .WithSummary("Offers on sale in the store")
            .CacheOutput(policy => policy.Expire(TimeSpan.FromSeconds(30)));

        store.MapPost("/purchases", PurchaseAsync)
            .WithSummary("Buy an offer with soft currency. Requires an Idempotency-Key header; retrying with it never charges twice")
            .RequireAuthorization()
            .RequirePlayerRateLimit("purchase", options => options.Purchase)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        var me = app.MapGroup("/api/v1/players/me").WithTags("Players").RequireAuthorization();

        me.MapGet("/wallet", GetWalletAsync)
            .WithSummary("Balances of the authenticated player (opened with a welcome grant on first use)");

        me.MapGet("/ledger", GetLedgerAsync)
            .WithSummary("Currency movements, newest first; pass nextBefore as ?before= for older ones");

        me.MapGet("/inventory", GetInventoryAsync)
            .WithSummary("Items the authenticated player owns");

        return app;
    }

    private static async Task<Ok<IReadOnlyList<OfferView>>> ListOffersAsync(ListOffersHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(cancellationToken));

    private static async Task<Results<Created<PurchaseReceipt>, ProblemHttpResult>> PurchaseAsync(
        PurchaseRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        HttpContext httpContext,
        PurchaseOfferHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new PurchaseOfferCommand(httpContext.User.GetPlayerId(), request.Sku, idempotencyKey), cancellationToken);

        if (!result.IsSuccess)
        {
            return (ProblemHttpResult)result.Error.ToProblem();
        }

        // A replay gets the original response, flagged so clients and logs can tell nothing new was charged.
        if (result.Value.IsReplay)
        {
            httpContext.Response.Headers[ReplayedHeader] = "true";
        }

        return TypedResults.Created((string?)null, result.Value.Receipt);
    }

    private static async Task<Ok<IReadOnlyList<WalletView>>> GetWalletAsync(
        HttpContext httpContext, GetWalletHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken));

    private static async Task<Ok<LedgerPage>> GetLedgerAsync(
        HttpContext httpContext, GetLedgerHandler handler, CancellationToken cancellationToken,
        long? before = null, int limit = GetLedgerHandler.DefaultLimit) =>
        TypedResults.Ok(await handler.HandleAsync(new GetLedgerQuery(httpContext.User.GetPlayerId(), before, limit), cancellationToken));

    private static async Task<Ok<IReadOnlyList<InventoryItemView>>> GetInventoryAsync(
        HttpContext httpContext, GetInventoryHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(httpContext.User.GetPlayerId(), cancellationToken));
}
