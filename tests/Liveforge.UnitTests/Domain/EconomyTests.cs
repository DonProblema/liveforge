using Liveforge.Domain.Economy;

namespace Liveforge.UnitTests.Domain;

public sealed class EconomyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NewWallet_StartsWithTheWelcomeGrant_RecordedInTheLedger()
    {
        var (wallet, grant) = Wallet.Open(Guid.CreateVersion7(), Currency.Coins, Now);

        wallet.Balance.ShouldBe(Wallet.WelcomeGrant);
        grant.Amount.ShouldBe(Wallet.WelcomeGrant);
        grant.BalanceAfter.ShouldBe(Wallet.WelcomeGrant);
        grant.Reason.ShouldBe(LedgerReason.WelcomeGrant);
    }

    [Fact]
    public void Debit_MoreThanTheBalance_FailsAndChangesNothing()
    {
        var (wallet, _) = Wallet.Open(Guid.CreateVersion7(), Currency.Coins, Now);

        wallet.Debit(Wallet.WelcomeGrant + 1, LedgerReason.Purchase, null, Now).Error.ShouldBe(EconomyErrors.InsufficientFunds);

        wallet.Balance.ShouldBe(Wallet.WelcomeGrant);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositiveAmounts_AreRejected(long amount)
    {
        var (wallet, _) = Wallet.Open(Guid.CreateVersion7(), Currency.Coins, Now);

        wallet.Credit(amount, LedgerReason.Grant, null, Now).Error.ShouldBe(EconomyErrors.InvalidAmount);
        wallet.Debit(amount, LedgerReason.Purchase, null, Now).Error.ShouldBe(EconomyErrors.InvalidAmount);
    }

    [Fact]
    public void TheLedgerAlwaysExplainsTheBalance()
    {
        var (wallet, grant) = Wallet.Open(Guid.CreateVersion7(), Currency.Coins, Now);
        List<LedgerEntry> ledger = [grant];

        ledger.Add(wallet.Debit(300, LedgerReason.Purchase, Guid.CreateVersion7(), Now).Value);
        ledger.Add(wallet.Credit(50, LedgerReason.Grant, null, Now).Value);
        ledger.Add(wallet.Debit(750, LedgerReason.Purchase, Guid.CreateVersion7(), Now).Value);

        wallet.Balance.ShouldBe(0);
        ledger.Sum(e => e.Amount).ShouldBe(wallet.Balance);
        ledger.Select(e => e.BalanceAfter).ShouldBe([1_000L, 700L, 750L, 0L]);
    }

    [Fact]
    public void Inventory_RespectsTheItemCap()
    {
        var item = InventoryItem.Empty(Guid.CreateVersion7(), "skin-neon-runner", Now);

        item.Add(1, maxOwned: 1, Now).IsSuccess.ShouldBeTrue();
        item.Add(1, maxOwned: 1, Now).Error.ShouldBe(EconomyErrors.ItemLimitReached);
        item.Quantity.ShouldBe(1);
    }

    [Fact]
    public void Inventory_WithoutACap_Accumulates()
    {
        var item = InventoryItem.Empty(Guid.CreateVersion7(), "revive-token", Now);

        item.Add(3, maxOwned: null, Now);
        item.Add(3, maxOwned: null, Now);

        item.Quantity.ShouldBe(6);
    }

    [Theory]
    [InlineData("0b6f5c1e-7a3d-4d8e-9f00-123456789abc", true)]
    [InlineData("purchase-001", true)]
    [InlineData("short", false)]
    [InlineData("has space here", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IdempotencyKey_Validation(string? key, bool valid) =>
        IdempotencyKey.Create(key).IsSuccess.ShouldBe(valid);

    [Fact]
    public void IdempotencyKey_LongerThan64_IsRejected() =>
        IdempotencyKey.Create(new string('k', 65)).IsSuccess.ShouldBeFalse();
}
