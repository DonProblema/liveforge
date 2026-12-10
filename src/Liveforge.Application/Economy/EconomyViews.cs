using Liveforge.Domain.Economy;

namespace Liveforge.Application.Economy;

public sealed record WalletView(Currency Currency, long Balance);

public sealed record LedgerEntryView(
    Guid Id, long Sequence, Currency Currency, long Amount, long BalanceAfter, LedgerReason Reason, Guid? ReferenceId, DateTimeOffset CreatedAt);

/// <param name="NextBefore">Pass as <c>before</c> to get the next (older) page; null on the last page.</param>
public sealed record LedgerPage(IReadOnlyList<LedgerEntryView> Entries, long? NextBefore);

public sealed record InventoryItemView(string ItemKey, int Quantity, DateTimeOffset AcquiredAt);

public sealed record OfferView(string Sku, string Name, string ItemKey, int Quantity, Currency Currency, long Price, int? MaxOwned);

public sealed record PurchaseReceipt(
    Guid PurchaseId,
    string Sku,
    string ItemKey,
    int Quantity,
    Currency Currency,
    long Price,
    long BalanceAfter,
    int QuantityOwnedAfter,
    DateTimeOffset PurchasedAt)
{
    public static PurchaseReceipt From(Purchase purchase) => new(
        purchase.Id,
        purchase.Sku,
        purchase.ItemKey,
        purchase.Quantity,
        purchase.Price.Currency,
        purchase.Price.Amount,
        purchase.BalanceAfter,
        purchase.QuantityOwnedAfter,
        purchase.CreatedAt);
}

/// <param name="IsReplay">True when the key had already been used for this purchase: nothing was charged now.</param>
public sealed record PurchaseOutcome(PurchaseReceipt Receipt, bool IsReplay);
