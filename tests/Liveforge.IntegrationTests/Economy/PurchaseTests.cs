using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Economy;
using Liveforge.Domain.Economy;
using Liveforge.Infrastructure.Persistence;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Liveforge.IntegrationTests.Economy;

public sealed class PurchaseTests(LiveforgeApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Dictionary<string, object>>(Ct))!["code"].ToString()!;

    [Fact]
    public async Task Catalog_ListsTheSeededOffers()
    {
        var offers = (await factory.CreateClient().GetFromJsonAsync<List<OfferView>>("/api/v1/store/offers", LeaderboardTestData.Json, Ct))!;

        offers.Select(o => o.Sku).ShouldBe(["revive-pack-3", "xp-booster-1h", "skin-neon-runner"]);
        offers.Single(o => o.Sku == "skin-neon-runner").MaxOwned.ShouldBe(1);
    }

    [Fact]
    public async Task NewPlayers_StartWithTheWelcomeGrant_EvenWhenTheFirstRequestsRace()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);

        var balances = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.BalanceAsync()));

        balances.ShouldAllBe(b => b == Wallet.WelcomeGrant);
        (await api.LedgerAsync()).Entries.ShouldHaveSingleItem().Reason.ShouldBe(LedgerReason.WelcomeGrant);
    }

    [Fact]
    public async Task Purchase_ChargesTheWallet_GrantsTheItem_AndAppearsInTheLedger()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);

        var response = await api.PurchaseAsync("revive-pack-3", EconomyApi.NewKey());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var receipt = (await response.Content.ReadFromJsonAsync<PurchaseReceipt>(LeaderboardTestData.Json, Ct))!;
        receipt.BalanceAfter.ShouldBe(850);
        receipt.QuantityOwnedAfter.ShouldBe(3);
        (await api.BalanceAsync()).ShouldBe(850);
        (await api.InventoryAsync()).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            item => item.ItemKey.ShouldBe("revive-token"),
            item => item.Quantity.ShouldBe(3));
        var latest = (await api.LedgerAsync()).Entries[0];
        latest.Amount.ShouldBe(-150);
        latest.ReferenceId.ShouldBe(receipt.PurchaseId);
    }

    [Fact]
    public async Task RetryWithTheSameKey_ReturnsTheSameReceipt_AndChargesOnce()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);
        var key = EconomyApi.NewKey();
        var first = await api.PurchaseAsync("xp-booster-1h", key);

        var retry = await api.PurchaseAsync("xp-booster-1h", key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        (await retry.Content.ReadAsStringAsync(Ct)).ShouldBe(await first.Content.ReadAsStringAsync(Ct));
        (await api.BalanceAsync()).ShouldBe(700);
    }

    [Fact]
    public async Task SameKeySentConcurrently_CreatesOnePurchase()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);
        var key = EconomyApi.NewKey();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.PurchaseAsync("xp-booster-1h", key)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
        var receipts = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<PurchaseReceipt>(LeaderboardTestData.Json, Ct)));
        receipts.Select(r => r!.PurchaseId).Distinct().ShouldHaveSingleItem();
        (await api.BalanceAsync()).ShouldBe(700);
    }

    [Fact]
    public async Task ConcurrentPurchases_CannotSpendTheSameCoinsTwice()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);
        await api.BalanceAsync(); // open the wallet: 1000 coins, enough for 3 boosters at 300

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.PurchaseAsync("xp-booster-1h", EconomyApi.NewKey())));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(3);
        responses.Where(r => r.StatusCode != HttpStatusCode.Created).ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        (await api.BalanceAsync()).ShouldBe(100);
        (await api.InventoryAsync()).Single().Quantity.ShouldBe(3);

        var ledger = await api.LedgerAsync("?limit=100");
        ledger.Entries.Sum(e => e.Amount).ShouldBe(100); // the ledger explains the balance
    }

    [Fact]
    public async Task CappedItem_ConcurrentPurchases_GrantItOnce()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => api.PurchaseAsync("skin-neon-runner", EconomyApi.NewKey())));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        (await api.BalanceAsync()).ShouldBe(200);
        (await api.InventoryAsync()).Single().Quantity.ShouldBe(1);
    }

    [Fact]
    public async Task WithoutAnIdempotencyKey_Returns400()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);

        var response = await api.PurchaseAsync("xp-booster-1h", idempotencyKey: null);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).ShouldBe("economy.invalid_idempotency_key");
    }

    [Fact]
    public async Task ReusingAKeyForAnotherOffer_Returns422()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);
        var key = EconomyApi.NewKey();
        await api.PurchaseAsync("xp-booster-1h", key);

        var response = await api.PurchaseAsync("revive-pack-3", key);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorCodeAsync(response)).ShouldBe("economy.idempotency_key_reused");
    }

    [Fact]
    public async Task UnknownOffer_Returns404()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);

        (await api.PurchaseAsync("does-not-exist", EconomyApi.NewKey())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Ledger_IsPagedNewestFirst()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);
        for (var i = 0; i < 3; i++)
        {
            (await api.PurchaseAsync("revive-pack-3", EconomyApi.NewKey())).EnsureSuccessStatusCode();
        }

        var first = await api.LedgerAsync("?limit=2");
        var second = await api.LedgerAsync($"?limit=2&before={first.NextBefore}");

        first.Entries.Select(e => e.BalanceAfter).ShouldBe([550L, 700L]);
        second.Entries.Select(e => e.BalanceAfter).ShouldBe([850L, 1_000L]);
        second.NextBefore.ShouldBeNull();
    }

    [Fact]
    public async Task TheDatabaseRefusesNegativeBalances_EvenIfTheApplicationHadABug()
    {
        var api = await EconomyApi.ForNewPlayerAsync(factory);
        await api.BalanceAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();

        var exception = await Should.ThrowAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE liveforge.wallets SET balance = -1", Ct));

        exception.ConstraintName.ShouldBe("ck_wallets_balance_non_negative");
    }
}
