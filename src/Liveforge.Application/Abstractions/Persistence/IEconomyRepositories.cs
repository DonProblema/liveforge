using Liveforge.Domain.Economy;

namespace Liveforge.Application.Abstractions.Persistence;

public interface IWalletRepository
{
    /// <summary>
    /// The player's wallet, tracked for update. A missing wallet is opened with its welcome grant in one atomic
    /// statement, so concurrent first requests open it exactly once.
    /// </summary>
    Task<Wallet> GetOrOpenAsync(Guid playerId, Currency currency, CancellationToken cancellationToken);

    void AddLedgerEntry(LedgerEntry entry);

    /// <summary>Newest first, entries before sequence number <paramref name="before"/> (keyset pagination).</summary>
    Task<IReadOnlyList<LedgerEntry>> GetLedgerAsync(Guid playerId, long? before, int limit, CancellationToken cancellationToken);
}

public interface IStoreCatalog
{
    Task<IReadOnlyList<StoreOffer>> GetActiveOffersAsync(CancellationToken cancellationToken);

    /// <summary>The offer if it exists and is on sale.</summary>
    Task<StoreOffer?> GetActiveOfferAsync(string sku, CancellationToken cancellationToken);
}

public interface IInventoryRepository
{
    /// <summary>Tracked for update; null if the player never owned the item.</summary>
    Task<InventoryItem?> GetAsync(Guid playerId, string itemKey, CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryItem>> GetAllAsync(Guid playerId, CancellationToken cancellationToken);

    void Add(InventoryItem item);
}

public interface IPurchaseRepository
{
    Task<Purchase?> GetAsync(Guid playerId, IdempotencyKey idempotencyKey, CancellationToken cancellationToken);

    void Add(Purchase purchase);
}
