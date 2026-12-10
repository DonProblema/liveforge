namespace Liveforge.Domain.Economy;

/// <summary>
/// Something the store sells: a quantity of one item for a price. Offers are data (seeded today, edited from the
/// admin panel later), so the catalog changes without a deploy.
/// </summary>
public sealed class StoreOffer
{
    public StoreOffer(string sku, string name, string itemKey, int quantity, Price price, int? maxOwned, bool isActive)
    {
        Sku = sku;
        Name = name;
        ItemKey = itemKey;
        Quantity = quantity;
        PriceCurrency = price.Currency;
        PriceAmount = price.Amount;
        MaxOwned = maxOwned;
        IsActive = isActive;
    }

    // Required by EF Core for materialisation.
    private StoreOffer()
    {
        Sku = null!;
        Name = null!;
        ItemKey = null!;
    }

    public const int MaxKeyLength = 64;

    public string Sku { get; private set; }

    public string Name { get; private set; }

    /// <summary>The inventory item this offer grants.</summary>
    public string ItemKey { get; private set; }

    public int Quantity { get; private set; }

    public Price Price => new(PriceCurrency, PriceAmount);

    // Stored as two columns (EF Core cannot seed complex types).
    private Currency PriceCurrency { get; set; }

    private long PriceAmount { get; set; }

    /// <summary>Most a player may own of the item (1 for cosmetics), or null for consumables without a cap.</summary>
    public int? MaxOwned { get; private set; }

    public bool IsActive { get; private set; }
}
