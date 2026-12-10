using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Economy;
using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class WalletRepository(LiveforgeDbContext dbContext, TimeProvider timeProvider) : IWalletRepository
{
    public async Task<Wallet> GetOrOpenAsync(Guid playerId, Currency currency, CancellationToken cancellationToken)
    {
        var wallet = await FindAsync(playerId, currency, cancellationToken);
        if (wallet is not null)
        {
            return wallet;
        }

        // Opens the wallet and writes its welcome grant in one statement. ON CONFLICT DO NOTHING makes concurrent
        // first requests safe: only the request that inserted the wallet writes the grant.
        var now = timeProvider.GetUtcNow();
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            WITH opened AS (
                INSERT INTO liveforge.wallets (player_id, currency, balance, created_at, updated_at)
                VALUES ({playerId}, {currency.ToString()}, {Wallet.WelcomeGrant}, {now}, {now})
                ON CONFLICT (player_id, currency) DO NOTHING
                RETURNING player_id, currency, balance)
            INSERT INTO liveforge.ledger_entries (id, player_id, currency, amount, balance_after, reason, reference_id, created_at)
            SELECT {Guid.CreateVersion7(now)}, player_id, currency, balance, balance, {nameof(LedgerReason.WelcomeGrant)}, NULL, {now}
            FROM opened
            """,
            cancellationToken);

        return await FindAsync(playerId, currency, cancellationToken)
            ?? throw new InvalidOperationException($"Wallet for player {playerId} was not opened.");
    }

    public void AddLedgerEntry(LedgerEntry entry) => dbContext.LedgerEntries.Add(entry);

    public async Task<IReadOnlyList<LedgerEntry>> GetLedgerAsync(Guid playerId, long? before, int limit, CancellationToken cancellationToken) =>
        await dbContext.LedgerEntries.AsNoTracking()
            .Where(e => e.PlayerId == playerId && (before == null || e.Sequence < before))
            .OrderByDescending(e => e.Sequence)
            .Take(limit)
            .ToListAsync(cancellationToken);

    private Task<Wallet?> FindAsync(Guid playerId, Currency currency, CancellationToken cancellationToken) =>
        dbContext.Wallets.SingleOrDefaultAsync(w => w.PlayerId == playerId && w.Currency == currency, cancellationToken);
}

internal sealed class StoreCatalog(LiveforgeDbContext dbContext) : IStoreCatalog
{
    public async Task<IReadOnlyList<StoreOffer>> GetActiveOffersAsync(CancellationToken cancellationToken) =>
        await dbContext.StoreOffers.AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => EF.Property<long>(o, "PriceAmount")).ThenBy(o => o.Sku)
            .ToListAsync(cancellationToken);

    public Task<StoreOffer?> GetActiveOfferAsync(string sku, CancellationToken cancellationToken) =>
        dbContext.StoreOffers.AsNoTracking().SingleOrDefaultAsync(o => o.Sku == sku && o.IsActive, cancellationToken);
}

internal sealed class InventoryRepository(LiveforgeDbContext dbContext) : IInventoryRepository
{
    public Task<InventoryItem?> GetAsync(Guid playerId, string itemKey, CancellationToken cancellationToken) =>
        dbContext.InventoryItems.SingleOrDefaultAsync(i => i.PlayerId == playerId && i.ItemKey == itemKey, cancellationToken);

    public async Task<IReadOnlyList<InventoryItem>> GetAllAsync(Guid playerId, CancellationToken cancellationToken) =>
        await dbContext.InventoryItems.AsNoTracking()
            .Where(i => i.PlayerId == playerId)
            .OrderBy(i => i.ItemKey)
            .ToListAsync(cancellationToken);

    public void Add(InventoryItem item) => dbContext.InventoryItems.Add(item);
}

internal sealed class PurchaseRepository(LiveforgeDbContext dbContext) : IPurchaseRepository
{
    public Task<Purchase?> GetAsync(Guid playerId, IdempotencyKey idempotencyKey, CancellationToken cancellationToken) =>
        dbContext.Purchases.AsNoTracking()
            .SingleOrDefaultAsync(p => p.PlayerId == playerId && p.IdempotencyKey == idempotencyKey, cancellationToken);

    public void Add(Purchase purchase) => dbContext.Purchases.Add(purchase);
}
