using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Economy;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Economy;

public sealed record PurchaseOfferCommand(Guid PlayerId, string? Sku, string? IdempotencyKey);

/// <summary>
/// Buys a store offer with soft currency. Three layers keep it safe against double spending:
/// <list type="number">
/// <item><b>Idempotency key:</b> the same request sent twice (retry after a timeout, double tap) is charged once.
/// (player, key) is unique in the database, so even two copies racing each other create one purchase.</item>
/// <item><b>Optimistic concurrency on the wallet:</b> two different purchases racing on the same coins cannot both
/// spend them. The loser re-reads the wallet and tries again, and then sees the real balance.</item>
/// <item><b>One transaction:</b> debit, ledger entry, inventory and purchase record are committed together or not
/// at all, and a database CHECK keeps balances from ever going negative.</item>
/// </list>
/// </summary>
public sealed partial class PurchaseOfferHandler(
    IStoreCatalog catalog,
    IWalletRepository wallets,
    IInventoryRepository inventory,
    IPurchaseRepository purchases,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<PurchaseOfferHandler> logger)
{
    /// <summary>Attempts before giving up under sustained contention; the client can retry with the same key.</summary>
    public const int MaxAttempts = 3;

    /// <summary>Unique index on (player_id, idempotency_key): the database-level guarantee for layer 1.</summary>
    public const string IdempotencyIndex = "ix_purchases_player_id_idempotency_key";

    public async Task<Result<PurchaseOutcome>> HandleAsync(PurchaseOfferCommand command, CancellationToken cancellationToken)
    {
        var key = IdempotencyKey.Create(command.IdempotencyKey);
        if (!key.IsSuccess)
        {
            return key.Error;
        }

        var sku = command.Sku ?? string.Empty;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var existing = await purchases.GetAsync(command.PlayerId, key.Value, cancellationToken);
            if (existing is not null)
            {
                return Replay(existing, sku);
            }

            try
            {
                return await TryPurchaseAsync(command.PlayerId, sku, key.Value, cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                // Another purchase changed the wallet (or the same item) since we read it.
                EconomyMetrics.Conflict();
            }
            catch (UniqueConstraintViolationException exception)
            {
                // Either the same key won a race (the next attempt replays it) or a first inventory row for the
                // same item was created concurrently (the next attempt reads it).
                LogUniqueConflict(logger, command.PlayerId, exception.ConstraintName);
                EconomyMetrics.Conflict();
            }

            unitOfWork.DiscardChanges();
        }

        EconomyMetrics.Purchase(sku, EconomyErrors.ConcurrentUpdate.Code);
        return EconomyErrors.ConcurrentUpdate;
    }

    private async Task<Result<PurchaseOutcome>> TryPurchaseAsync(
        Guid playerId, string sku, IdempotencyKey key, CancellationToken cancellationToken)
    {
        var offer = await catalog.GetActiveOfferAsync(sku, cancellationToken);
        if (offer is null)
        {
            return Fail(sku, EconomyErrors.OfferNotFound);
        }

        var now = TruncateToMicroseconds(timeProvider.GetUtcNow());
        var wallet = await wallets.GetOrOpenAsync(playerId, offer.Price.Currency, cancellationToken);
        var item = await inventory.GetAsync(playerId, offer.ItemKey, cancellationToken);
        var isNewItem = item is null;
        item ??= InventoryItem.Empty(playerId, offer.ItemKey, now);

        var granted = item.Add(offer.Quantity, offer.MaxOwned, now);
        if (!granted.IsSuccess)
        {
            return Fail(sku, granted.Error);
        }

        var purchaseId = Guid.CreateVersion7(now);
        var debit = wallet.Debit(offer.Price.Amount, LedgerReason.Purchase, purchaseId, now);
        if (!debit.IsSuccess)
        {
            return Fail(sku, debit.Error);
        }

        var purchase = new Purchase(purchaseId, playerId, key, offer, wallet.Balance, item.Quantity, now);
        wallets.AddLedgerEntry(debit.Value);
        purchases.Add(purchase);
        if (isNewItem)
        {
            inventory.Add(item);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        EconomyMetrics.Purchase(sku, "completed");
        EconomyMetrics.Spent(offer.Price);
        return new PurchaseOutcome(PurchaseReceipt.From(purchase), IsReplay: false);
    }

    private static Result<PurchaseOutcome> Replay(Purchase existing, string sku)
    {
        if (!existing.IsSameRequest(sku))
        {
            return Fail(sku, EconomyErrors.IdempotencyKeyReused);
        }

        EconomyMetrics.Purchase(sku, "replayed");
        return new PurchaseOutcome(PurchaseReceipt.From(existing), IsReplay: true);
    }

    /// <summary>
    /// Postgres stores microseconds. Truncating up front makes the first response and every replay of it identical.
    /// </summary>
    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        new(value.Ticks - (value.Ticks % 10), value.Offset);

    private static Error Fail(string sku, Error error)
    {
        EconomyMetrics.Purchase(sku, error.Code);
        return error;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Purchase by {PlayerId} hit unique constraint {Constraint}; retrying")]
    private static partial void LogUniqueConflict(ILogger logger, Guid playerId, string? constraint);
}
