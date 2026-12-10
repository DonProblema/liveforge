using Liveforge.Domain.Common;

namespace Liveforge.Domain.Economy;

/// <summary>How many of one item a player owns.</summary>
public sealed class InventoryItem
{
    private InventoryItem(Guid playerId, string itemKey, DateTimeOffset now)
    {
        PlayerId = playerId;
        ItemKey = itemKey;
        AcquiredAt = now;
        UpdatedAt = now;
    }

    // Required by EF Core for materialisation.
    private InventoryItem() => ItemKey = null!;

    public Guid PlayerId { get; private set; }

    public string ItemKey { get; private set; }

    public int Quantity { get; private set; }

    public DateTimeOffset AcquiredAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static InventoryItem Empty(Guid playerId, string itemKey, DateTimeOffset now) => new(playerId, itemKey, now);

    public Result Add(int quantity, int? maxOwned, DateTimeOffset now)
    {
        if (quantity <= 0)
        {
            return EconomyErrors.InvalidAmount;
        }

        if (maxOwned is { } max && Quantity + quantity > max)
        {
            return EconomyErrors.ItemLimitReached;
        }

        Quantity += quantity;
        UpdatedAt = now;
        return Result.Success();
    }
}
