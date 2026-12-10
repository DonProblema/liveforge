using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Economy;

namespace Liveforge.Application.Economy;

public sealed class GetWalletHandler(IWalletRepository wallets)
{
    public async Task<IReadOnlyList<WalletView>> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var coins = await wallets.GetOrOpenAsync(playerId, Currency.Coins, cancellationToken);
        return [new WalletView(coins.Currency, coins.Balance)];
    }
}

public sealed record GetLedgerQuery(Guid PlayerId, long? Before, int Limit);

public sealed class GetLedgerHandler(IWalletRepository wallets)
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;

    public async Task<LedgerPage> HandleAsync(GetLedgerQuery query, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(query.Limit, 1, MaxLimit);

        // One extra row tells whether there is another page, without a COUNT.
        var rows = await wallets.GetLedgerAsync(query.PlayerId, query.Before, limit + 1, cancellationToken);
        var page = rows.Take(limit)
            .Select(e => new LedgerEntryView(e.Id, e.Sequence, e.Currency, e.Amount, e.BalanceAfter, e.Reason, e.ReferenceId, e.CreatedAt))
            .ToList();

        return new LedgerPage(page, rows.Count > limit ? page[^1].Sequence : null);
    }
}

public sealed class GetInventoryHandler(IInventoryRepository inventory)
{
    public async Task<IReadOnlyList<InventoryItemView>> HandleAsync(Guid playerId, CancellationToken cancellationToken) =>
        (await inventory.GetAllAsync(playerId, cancellationToken))
            .Where(i => i.Quantity > 0)
            .Select(i => new InventoryItemView(i.ItemKey, i.Quantity, i.AcquiredAt))
            .ToList();
}

public sealed class ListOffersHandler(IStoreCatalog catalog)
{
    public async Task<IReadOnlyList<OfferView>> HandleAsync(CancellationToken cancellationToken) =>
        (await catalog.GetActiveOffersAsync(cancellationToken))
            .Select(o => new OfferView(o.Sku, o.Name, o.ItemKey, o.Quantity, o.Price.Currency, o.Price.Amount, o.MaxOwned))
            .ToList();
}
