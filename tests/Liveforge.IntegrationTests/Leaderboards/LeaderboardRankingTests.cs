using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.IntegrationTests.Accounts;

namespace Liveforge.IntegrationTests.Leaderboards;

public sealed class LeaderboardRankingTests(LiveforgeApiFactory factory)
{
    private readonly LeaderboardTestData _data = new(factory.Services);
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<LeaderboardPage> GetTopAsync(string key, int top = 10, int? season = null)
    {
        var url = $"/api/v1/leaderboards/{key}?top={top}" + (season is null ? "" : $"&season={season}");
        var response = await _client.GetAsync(new Uri(url, UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<LeaderboardPage>(LeaderboardTestData.Json, Ct))!;
    }

    [Fact]
    public async Task SeededLeaderboards_AreListed()
    {
        var list = (await _client.GetFromJsonAsync<List<LeaderboardSummary>>("/api/v1/leaderboards", LeaderboardTestData.Json, Ct))!;

        list.Select(l => l.Key).ShouldContain("endless-run");
        list.Single(l => l.Key == "time-trial").SortOrder.ShouldBe(SortOrder.LowerIsBetter);
    }

    [Fact]
    public async Task Top_RanksByBestScore_AndBreaksTiesByWhoGotThereFirst()
    {
        var key = await _data.CreateLeaderboardAsync();
        var p = await _data.CreatePlayersAsync(4);
        var now = DateTimeOffset.UtcNow;
        await _data.RecordAsync(key, p[0], 500, now.AddSeconds(-30));
        await _data.RecordAsync(key, p[1], 900, now.AddSeconds(-20));
        await _data.RecordAsync(key, p[2], 500, now.AddSeconds(-40)); // same score as p0, but earlier
        await _data.RecordAsync(key, p[3], 100, now.AddSeconds(-10));
        await _data.RecordAsync(key, p[3], 50, now);                   // worse: must not replace 100

        var page = await GetTopAsync(key);

        page.Entries.Select(e => (e.Rank, e.PlayerId, e.Score)).ShouldBe(
        [
            (1, p[1], 900L),
            (2, p[2], 500L),
            (3, p[0], 500L),
            (4, p[3], 100L),
        ]);
        page.Entries[0].DisplayName.ShouldStartWith("Player ");
    }

    [Fact]
    public async Task LowerIsBetterBoards_RankAscending()
    {
        var key = await _data.CreateLeaderboardAsync(SortOrder.LowerIsBetter);
        var p = await _data.CreatePlayersAsync(3);
        await _data.RecordAsync(key, p[0], 61_000);
        await _data.RecordAsync(key, p[1], 59_500);
        await _data.RecordAsync(key, p[2], 75_000);
        await _data.RecordAsync(key, p[2], 58_000); // improved time

        var page = await GetTopAsync(key);

        page.Entries.Select(e => e.PlayerId).ShouldBe([p[2], p[1], p[0]]);
        page.Entries[0].Score.ShouldBe(58_000);
    }

    [Fact]
    public async Task ConcurrentSubmissionsFromOnePlayer_KeepTheBestInPostgresAndRedis()
    {
        var key = await _data.CreateLeaderboardAsync();
        var player = (await _data.CreatePlayersAsync(1))[0];
        var scores = Enumerable.Range(1, 30).Select(i => (long)(i * 37 % 1000)).ToList();

        await Task.WhenAll(scores.Select(score => _data.RecordAsync(key, player, score)));

        var top = await GetTopAsync(key);
        top.Entries.ShouldHaveSingleItem().Score.ShouldBe(scores.Max());

        // A different query than above: the 2 s output cache must not answer this read.
        await _data.WipeRedisRankingAsync(key);
        (await GetTopAsync(key, top: 5)).Entries.ShouldHaveSingleItem().Score.ShouldBe(scores.Max());
    }

    [Fact]
    public async Task WhenRedisLosesTheData_TheNextReadRebuildsItFromPostgres()
    {
        var key = await _data.CreateLeaderboardAsync();
        var players = await _data.CreatePlayersAsync(25);
        for (var i = 0; i < players.Count; i++)
        {
            await _data.RecordAsync(key, players[i], 1000 - i);
        }

        var before = await GetTopAsync(key, top: 25);
        await _data.WipeRedisRankingAsync(key);
        (await _data.RedisMembersAsync(key)).ShouldBe(0);

        var after = await GetTopAsync(key, top: 30); // different query, so the output cache can't answer it

        after.Entries.ShouldBe(before.Entries);
        (await _data.RedisMembersAsync(key)).ShouldBe(25);
    }

    [Fact]
    public async Task MyStanding_ReturnsRankAndFivePlayersOnEachSide()
    {
        var key = await _data.CreateLeaderboardAsync();
        var others = await _data.CreatePlayersAsync(20);
        for (var i = 0; i < others.Count; i++)
        {
            await _data.RecordAsync(key, others[i], 2000 - (i * 10)); // 2000, 1990, ... 1810
        }

        var api = new AccountsApi(factory.CreateClient());
        var me = await api.RegisterNewPlayerAsync();
        await _data.RecordAsync(key, me.PlayerId, 1905); // between 1910 (rank 10) and 1900 (rank 11)

        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/leaderboards/{key}/me?range=5");
        request.Headers.Authorization = new("Bearer", me.AccessToken);
        var response = await _client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var standing = (await response.Content.ReadFromJsonAsync<PlayerStanding>(LeaderboardTestData.Json, Ct))!;
        standing.Player.Rank.ShouldBe(11);
        standing.Player.DisplayName.ShouldBe("Tester");
        standing.Neighbours.Select(n => n.Rank).ShouldBe(Enumerable.Range(6, 11));
    }

    [Fact]
    public async Task MyStanding_WithoutAScore_Returns404()
    {
        var key = await _data.CreateLeaderboardAsync();
        var me = await new AccountsApi(factory.CreateClient()).RegisterNewPlayerAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/leaderboards/{key}/me");
        request.Headers.Authorization = new("Bearer", me.AccessToken);

        var response = await _client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("leaderboards.player_not_ranked");
    }

    [Fact]
    public async Task UnknownLeaderboard_Returns404()
    {
        var response = await _client.GetAsync(new Uri("/api/v1/leaderboards/does-not-exist", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
