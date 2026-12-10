namespace Liveforge.Domain.Economy;

/// <summary>
/// A completed purchase. It doubles as the idempotency record: (player, idempotency key) is unique, and a retry with
/// the same key gets this purchase back instead of being charged again. Keys never expire, because the purchase
/// itself is kept as a record.
/// </summary>
public sealed class Purchase
{
    /// <param name="id">Chosen before the purchase is built, so the ledger entry can reference it.</param>
    public Purchase(
        Guid id, Guid playerId, IdempotencyKey idempotencyKey, StoreOffer offer, long balanceAfter, int quantityOwnedAfter, DateTimeOffset now)
    {
        Id = id;
        PlayerId = playerId;
        IdempotencyKey = idempotencyKey;
        Sku = offer.Sku;
        ItemKey = offer.ItemKey;
        Quantity = offer.Quantity;
        PriceCurrency = offer.Price.Currency;
        PriceAmount = offer.Price.Amount;
        BalanceAfter = balanceAfter;
        QuantityOwnedAfter = quantityOwnedAfter;
        CreatedAt = now;
    }

    // Required by EF Core for materialisation.
    private Purchase()
    {
        IdempotencyKey = null!;
        Sku = null!;
        ItemKey = null!;
    }

    public Guid Id { get; private set; }

    public Guid PlayerId { get; private set; }

    public IdempotencyKey IdempotencyKey { get; private set; }

    public string Sku { get; private set; }

    public string ItemKey { get; private set; }

    public int Quantity { get; private set; }

    /// <summary>The price paid, copied from the offer: later price changes do not rewrite history.</summary>
    public Price Price => new(PriceCurrency, PriceAmount);

    // Stored as two columns (EF Core cannot seed complex types).
    private Currency PriceCurrency { get; set; }

    private long PriceAmount { get; set; }

    public long BalanceAfter { get; private set; }

    public int QuantityOwnedAfter { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Whether a request with the same key asks for the same thing; otherwise the key was misused.</summary>
    public bool IsSameRequest(string sku) => string.Equals(Sku, sku, StringComparison.Ordinal);
}
