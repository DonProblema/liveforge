using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Economy;
using Liveforge.Domain.Common;
using Liveforge.Domain.Economy;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Liveforge.UnitTests.Economy;

public sealed class PurchaseTests
{
    private static readonly StoreOffer Skin = new("skin-neon", "Neon skin", "skin-neon-runner", 1, new Price(Currency.Coins, 600), maxOwned: 1, isActive: true);
    private static readonly StoreOffer Revives = new("revive-3", "3 revives", "revive-token", 3, new Price(Currency.Coins, 150), maxOwned: null, isActive: true);
    private static readonly StoreOffer Retired = new("old-offer", "Old", "old-item", 1, new Price(Currency.Coins, 10), maxOwned: null, isActive: false);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryEconomy _economy;
    private readonly EconomyUnitOfWork _unitOfWork;
    private readonly Guid _player = Guid.CreateVersion7();

    public PurchaseTests()
    {
        _economy = new InMemoryEconomy([Skin, Revives, Retired], _clock);
        _unitOfWork = new EconomyUnitOfWork(_economy);
    }

    private PurchaseOfferHandler Handler() =>
        new(_economy, _economy, _economy, _economy, _unitOfWork, _clock, NullLogger<PurchaseOfferHandler>.Instance);

    private Task<Result<PurchaseOutcome>> BuyAsync(string sku, string key = "purchase-key-1") =>
        Handler().HandleAsync(new PurchaseOfferCommand(_player, sku, key), CancellationToken.None);

    [Fact]
    public async Task Purchase_DebitsTheWallet_GrantsTheItem_AndWritesTheLedger()
    {
        var outcome = (await BuyAsync("revive-3")).Value;

        outcome.IsReplay.ShouldBeFalse();
        outcome.Receipt.BalanceAfter.ShouldBe(Wallet.WelcomeGrant - 150);
        outcome.Receipt.QuantityOwnedAfter.ShouldBe(3);
        _economy.Ledger.Select(e => (e.Reason, e.Amount)).ShouldBe([(LedgerReason.WelcomeGrant, 1_000L), (LedgerReason.Purchase, -150L)]);
        _economy.Ledger.Sum(e => e.Amount).ShouldBe(_economy.Wallets.Single().Balance);
        _economy.Ledger[^1].ReferenceId.ShouldBe(outcome.Receipt.PurchaseId);
        _unitOfWork.Commits.ShouldBe(1);
    }

    [Fact]
    public async Task SameKeyAgain_ReturnsTheOriginalReceipt_WithoutChargingAgain()
    {
        var first = (await BuyAsync("revive-3")).Value;

        var replay = (await BuyAsync("revive-3")).Value;

        replay.IsReplay.ShouldBeTrue();
        replay.Receipt.ShouldBe(first.Receipt);
        _economy.Wallets.Single().Balance.ShouldBe(Wallet.WelcomeGrant - 150);
        _unitOfWork.Commits.ShouldBe(1);
    }

    [Fact]
    public async Task SameKeyForADifferentOffer_IsRejected()
    {
        await BuyAsync("revive-3");

        (await BuyAsync("skin-neon")).Error.ShouldBe(EconomyErrors.IdempotencyKeyReused);
    }

    [Fact]
    public async Task NewKeys_BuyAgain()
    {
        await BuyAsync("revive-3", "key-number-1");
        var second = (await BuyAsync("revive-3", "key-number-2")).Value;

        second.Receipt.QuantityOwnedAfter.ShouldBe(6);
        second.Receipt.BalanceAfter.ShouldBe(Wallet.WelcomeGrant - 300);
    }

    [Fact]
    public async Task NotEnoughCoins_FailsAndChargesNothing()
    {
        await BuyAsync("skin-neon", "key-number-1");

        var result = await BuyAsync("revive-3", "key-number-2");
        result.IsSuccess.ShouldBeTrue(); // 1000 - 600 - 150 = 250 left

        (await BuyAsync("revive-3", "key-number-3")).IsSuccess.ShouldBeTrue(); // 100 left
        (await BuyAsync("revive-3", "key-number-4")).Error.ShouldBe(EconomyErrors.InsufficientFunds);
        _economy.Wallets.Single().Balance.ShouldBe(100);
    }

    [Fact]
    public async Task CappedItem_CannotBeBoughtTwice()
    {
        await BuyAsync("skin-neon", "key-number-1");

        (await BuyAsync("skin-neon", "key-number-2")).Error.ShouldBe(EconomyErrors.ItemLimitReached);
        _economy.Wallets.Single().Balance.ShouldBe(Wallet.WelcomeGrant - 600);
    }

    [Theory]
    [InlineData("does-not-exist")]
    [InlineData("old-offer")]
    public async Task UnknownOrInactiveOffer_IsNotFound(string sku) =>
        (await BuyAsync(sku)).Error.ShouldBe(EconomyErrors.OfferNotFound);

    [Fact]
    public async Task MissingIdempotencyKey_IsRejected() =>
        (await Handler().HandleAsync(new PurchaseOfferCommand(_player, "revive-3", null), CancellationToken.None))
            .Error.ShouldBe(EconomyErrors.InvalidIdempotencyKey);

    [Fact]
    public async Task ConcurrentChange_IsRetriedFromFreshReads()
    {
        _unitOfWork.FailNextCommitWith = new ConcurrencyConflictException("wallet changed");

        var result = await BuyAsync("revive-3");

        result.Value.Receipt.BalanceAfter.ShouldBe(Wallet.WelcomeGrant - 150); // charged once, not twice
        _unitOfWork.Discards.ShouldBe(1);
        _economy.Ledger.Count(e => e.Reason == LedgerReason.Purchase).ShouldBe(1);
    }

    [Fact]
    public async Task LosingARaceOnTheSameKey_ReplaysTheWinner()
    {
        // Simulates the other request committing between our read and our commit.
        _unitOfWork.FailNextCommitWith = new UniqueConstraintViolationException(
            "duplicate", PurchaseOfferHandler.IdempotencyIndex, new InvalidOperationException());
        _economy.OnDiscard = () => _economy.Purchases.Add(new Purchase(
            Guid.CreateVersion7(), _player, IdempotencyKey.FromTrusted("purchase-key-1"), Revives, 850, 3, _clock.GetUtcNow()));

        var result = await BuyAsync("revive-3");

        result.Value.IsReplay.ShouldBeTrue();
    }

    [Fact]
    public async Task Ledger_IsPagedNewestFirst()
    {
        for (var i = 1; i <= 3; i++)
        {
            await BuyAsync("revive-3", $"key-number-{i}");
        }

        var handler = new GetLedgerHandler(_economy);
        var first = await handler.HandleAsync(new GetLedgerQuery(_player, null, 2), CancellationToken.None);
        var second = await handler.HandleAsync(new GetLedgerQuery(_player, first.NextBefore, 2), CancellationToken.None);

        first.Entries.Select(e => e.BalanceAfter).ShouldBe([550L, 700L]);
        second.Entries.Select(e => e.BalanceAfter).ShouldBe([850L, 1_000L]);
        second.NextBefore.ShouldBeNull();
    }

    [Fact]
    public async Task SustainedContention_GivesUpWithARetryableError()
    {
        _unitOfWork.FailAlwaysWith = new ConcurrencyConflictException("wallet changed");

        (await BuyAsync("revive-3")).Error.ShouldBe(EconomyErrors.ConcurrentUpdate);
        _unitOfWork.Discards.ShouldBe(PurchaseOfferHandler.MaxAttempts);
    }
}

/// <summary>
/// In-memory store for all economy ports that behaves like the database across retries: new rows stay pending until
/// commit, and a discard drops them and rebuilds wallets and inventory from committed rows (the ledger and the
/// purchases are the truth), undoing in-place changes to tracked objects.
/// </summary>
internal sealed class InMemoryEconomy(IEnumerable<StoreOffer> offers, TimeProvider clock)
    : IStoreCatalog, IWalletRepository, IInventoryRepository, IPurchaseRepository
{
    private readonly List<StoreOffer> _offers = [.. offers];
    private readonly List<LedgerEntry> _pendingLedger = [];
    private readonly List<Purchase> _pendingPurchases = [];
    private readonly List<InventoryItem> _pendingItems = [];

    public List<Wallet> Wallets { get; } = [];

    public List<LedgerEntry> Ledger { get; } = [];

    public List<InventoryItem> Items { get; } = [];

    public List<Purchase> Purchases { get; } = [];

    /// <summary>Runs after a discard: lets a test commit a "concurrent" request in between attempts.</summary>
    public Action? OnDiscard { get; set; }

    public Task<IReadOnlyList<StoreOffer>> GetActiveOffersAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StoreOffer>>(_offers.Where(o => o.IsActive).ToList());

    public Task<StoreOffer?> GetActiveOfferAsync(string sku, CancellationToken cancellationToken) =>
        Task.FromResult(_offers.SingleOrDefault(o => o.Sku == sku && o.IsActive));

    public Task<Wallet> GetOrOpenAsync(Guid playerId, Currency currency, CancellationToken cancellationToken)
    {
        var wallet = Wallets.SingleOrDefault(w => w.PlayerId == playerId && w.Currency == currency);
        if (wallet is null)
        {
            // Opening commits immediately, as the atomic insert does in Postgres.
            (wallet, var grant) = Wallet.Open(playerId, currency, clock.GetUtcNow());
            Wallets.Add(wallet);
            Append(grant);
        }

        return Task.FromResult(wallet);
    }

    public void AddLedgerEntry(LedgerEntry entry) => _pendingLedger.Add(entry);

    public Task<IReadOnlyList<LedgerEntry>> GetLedgerAsync(Guid playerId, long? before, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LedgerEntry>>(Ledger
            .Where(e => e.PlayerId == playerId && (before == null || e.Sequence < before))
            .OrderByDescending(e => e.Sequence).Take(limit).ToList());

    /// <summary>Plays the database's identity column: commit order.</summary>
    private void Append(LedgerEntry entry)
    {
        typeof(LedgerEntry).GetProperty(nameof(LedgerEntry.Sequence))!.SetValue(entry, Ledger.Count + 1L);
        Ledger.Add(entry);
    }

    public Task<InventoryItem?> GetAsync(Guid playerId, string itemKey, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(i => i.PlayerId == playerId && i.ItemKey == itemKey));

    public Task<IReadOnlyList<InventoryItem>> GetAllAsync(Guid playerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InventoryItem>>(Items.Where(i => i.PlayerId == playerId).ToList());

    public void Add(InventoryItem item) => _pendingItems.Add(item);

    public Task<Purchase?> GetAsync(Guid playerId, IdempotencyKey idempotencyKey, CancellationToken cancellationToken) =>
        Task.FromResult(Purchases.SingleOrDefault(p => p.PlayerId == playerId && p.IdempotencyKey == idempotencyKey));

    public void Add(Purchase purchase) => _pendingPurchases.Add(purchase);

    public void Commit()
    {
        _pendingLedger.ForEach(Append);
        Purchases.AddRange(_pendingPurchases);
        Items.AddRange(_pendingItems);
        ClearPending();
    }

    public void Discard()
    {
        ClearPending();

        for (var i = 0; i < Wallets.Count; i++)
        {
            var old = Wallets[i];
            var (wallet, _) = Wallet.Open(old.PlayerId, old.Currency, old.CreatedAt);
            var delta = Ledger.Where(e => e.PlayerId == old.PlayerId && e.Reason != LedgerReason.WelcomeGrant).Sum(e => e.Amount);
            _ = delta >= 0
                ? delta == 0 ? null : wallet.Credit(delta, LedgerReason.Grant, null, old.UpdatedAt)
                : wallet.Debit(-delta, LedgerReason.Purchase, null, old.UpdatedAt);
            Wallets[i] = wallet;
        }

        for (var i = 0; i < Items.Count; i++)
        {
            var old = Items[i];
            var item = InventoryItem.Empty(old.PlayerId, old.ItemKey, old.AcquiredAt);
            var owned = Purchases.Where(p => p.PlayerId == old.PlayerId && p.ItemKey == old.ItemKey).Sum(p => p.Quantity);
            if (owned > 0)
            {
                item.Add(owned, null, old.UpdatedAt);
            }

            Items[i] = item;
        }

        OnDiscard?.Invoke();
    }

    private void ClearPending()
    {
        _pendingLedger.Clear();
        _pendingPurchases.Clear();
        _pendingItems.Clear();
    }
}

/// <summary>Commits or discards <see cref="InMemoryEconomy"/>'s pending changes, and can simulate conflicts.</summary>
internal sealed class EconomyUnitOfWork(InMemoryEconomy economy) : IUnitOfWork
{
    public int Commits { get; private set; }

    public int Discards { get; private set; }

    public Exception? FailNextCommitWith { get; set; }

    public Exception? FailAlwaysWith { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if ((FailNextCommitWith ?? FailAlwaysWith) is { } exception)
        {
            FailNextCommitWith = null;
            throw exception;
        }

        economy.Commit();
        Commits++;
        return Task.CompletedTask;
    }

    public void DiscardChanges()
    {
        Discards++;
        economy.Discard();
    }
}
