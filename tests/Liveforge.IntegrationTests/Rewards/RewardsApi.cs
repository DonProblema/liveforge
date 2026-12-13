using System.Net.Http.Headers;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;
using Liveforge.Application.Rewards;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;

namespace Liveforge.IntegrationTests.Rewards;

internal sealed class RewardsApi(HttpClient client, AuthTokens tokens)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Guid PlayerId => tokens.PlayerId;

    public static async Task<RewardsApi> ForNewPlayerAsync(LiveforgeApiFactory factory)
    {
        var tokens = await new AccountsApi(factory.CreateClient()).RegisterNewPlayerAsync();
        return new RewardsApi(factory.CreateClient(), tokens);
    }

    public Task<HttpResponseMessage> ClaimDailyAsync() => client.SendAsync(Authorized(HttpMethod.Post, "/api/v1/rewards/daily/claim"), Ct);

    public Task<HttpResponseMessage> ClaimAsync(Guid rewardId) =>
        client.SendAsync(Authorized(HttpMethod.Post, $"/api/v1/rewards/{rewardId}/claim"), Ct);

    public Task<DailyRewardStatus> DailyStatusAsync() => GetAsync<DailyRewardStatus>("/api/v1/rewards/daily");

    public Task<List<RewardView>> InboxAsync() => GetAsync<List<RewardView>>("/api/v1/rewards");

    public async Task<long> BalanceAsync() =>
        (await GetAsync<List<Liveforge.Application.Economy.WalletView>>("/api/v1/players/me/wallet")).Single().Balance;

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(LeaderboardTestData.Json, Ct))!;
    }

    private async Task<T> GetAsync<T>(string path) => await ReadAsync<T>(await client.SendAsync(Authorized(HttpMethod.Get, path), Ct));

    private HttpRequestMessage Authorized(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return request;
    }
}
