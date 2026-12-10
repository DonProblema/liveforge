using System.Net.Http.Headers;
using System.Net.Http.Json;
using Liveforge.Application.Economy;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;

namespace Liveforge.IntegrationTests.Economy;

internal sealed class EconomyApi(HttpClient client, string accessToken)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<EconomyApi> ForNewPlayerAsync(LiveforgeApiFactory factory)
    {
        var tokens = await new AccountsApi(factory.CreateClient()).RegisterNewPlayerAsync();
        return new EconomyApi(factory.CreateClient(), tokens.AccessToken);
    }

    public static string NewKey() => Guid.NewGuid().ToString();

    public Task<HttpResponseMessage> PurchaseAsync(string sku, string? idempotencyKey)
    {
        var request = Authorized(HttpMethod.Post, "/api/v1/store/purchases");
        request.Content = JsonContent.Create(new { sku });
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return client.SendAsync(request, Ct);
    }

    public async Task<long> BalanceAsync() =>
        (await GetAsync<List<WalletView>>("/api/v1/players/me/wallet")).Single().Balance;

    public Task<LedgerPage> LedgerAsync(string query = "") => GetAsync<LedgerPage>($"/api/v1/players/me/ledger{query}");

    public Task<List<InventoryItemView>> InventoryAsync() => GetAsync<List<InventoryItemView>>("/api/v1/players/me/inventory");

    private async Task<T> GetAsync<T>(string path)
    {
        var response = await client.SendAsync(Authorized(HttpMethod.Get, path), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(LeaderboardTestData.Json, Ct))!;
    }

    private HttpRequestMessage Authorized(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }
}
