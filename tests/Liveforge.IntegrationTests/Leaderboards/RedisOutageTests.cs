using System.Net.Http.Json;
using Liveforge.Application.Leaderboards;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Matches;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Leaderboards;

/// <summary>Runs the API against a Redis endpoint that doesn't exist: rankings must still be correct.</summary>
public sealed class RedisOutageTests(LiveforgeApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithRedisDown_ScoresAreStillRecordedAndRankingsServedFromPostgres()
    {
        await using var noRedis = factory.WithWebHostBuilder(builder => builder.UseSetting(
            "ConnectionStrings:redis", "localhost:1,abortConnect=false,connectTimeout=200,syncTimeout=200,asyncTimeout=200"));
        var data = new LeaderboardTestData(noRedis.Services);

        var key = await data.CreateLeaderboardAsync();
        var p = await data.CreatePlayersAsync(3);
        await data.RecordAsync(key, p[0], 10);
        await data.RecordAsync(key, p[1], 30);
        await data.RecordAsync(key, p[2], 20);

        var page = await noRedis.CreateClient().GetFromJsonAsync<LeaderboardPage>(
            $"/api/v1/leaderboards/{key}", LeaderboardTestData.Json, Ct);

        page!.Entries.Select(e => (e.Rank, e.PlayerId)).ShouldBe([(1, p[1]), (2, p[2]), (3, p[0])]);

        // Once Redis is back (the shared factory), the ranking is rebuilt from Postgres with the same result.
        var healed = await factory.CreateClient().GetFromJsonAsync<LeaderboardPage>(
            $"/api/v1/leaderboards/{key}", LeaderboardTestData.Json, Ct);
        healed!.Entries.ShouldBe(page.Entries);
    }

    [Fact]
    public async Task WithRedisDown_RateLimitsFailOpen_AndMatchesCanStillBePlayed()
    {
        await using var noRedis = factory.WithWebHostBuilder(builder => builder.UseSetting(
            "ConnectionStrings:redis", "localhost:1,abortConnect=false,connectTimeout=200,syncTimeout=200,asyncTimeout=200"));
        var tokens = await new AccountsApi(noRedis.CreateClient()).RegisterNewPlayerAsync();

        var response = await new MatchesApi(noRedis.CreateClient(), tokens.AccessToken).StartAsync("endless-run");

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.Created);
    }
}
