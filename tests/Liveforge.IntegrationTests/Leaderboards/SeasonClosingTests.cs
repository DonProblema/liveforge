using System.Net.Http.Json;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.IntegrationTests.Leaderboards;

public sealed class SeasonClosingTests(LiveforgeApiFactory factory)
{
    private readonly LeaderboardTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Closing_WritesFinalRanksThatMatchTheLiveRanking()
    {
        var key = await _data.CreateLeaderboardAsync();
        var p = await _data.CreatePlayersAsync(4);
        var now = DateTimeOffset.UtcNow;
        await _data.RecordAsync(key, p[0], 300, now.AddSeconds(-3));
        await _data.RecordAsync(key, p[1], 700, now.AddSeconds(-2));
        await _data.RecordAsync(key, p[2], 300, now.AddSeconds(-4));
        await _data.RecordAsync(key, p[3], 100, now.AddSeconds(-1));

        (await _data.CloseSeasonAsync(key)).ShouldBeTrue();

        var finalRanks = await _data.FinalRanksAsync(key);
        finalRanks[p[1]].ShouldBe(1);
        finalRanks[p[2]].ShouldBe(2);
        finalRanks[p[0]].ShouldBe(3);
        finalRanks[p[3]].ShouldBe(4);
    }

    [Fact]
    public async Task ConcurrentCloses_OnlyOneWins()
    {
        var key = await _data.CreateLeaderboardAsync();
        var player = (await _data.CreatePlayersAsync(1))[0];
        await _data.RecordAsync(key, player, 10);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _data.CloseSeasonAsync(key)));

        results.Count(closed => closed).ShouldBe(1);
    }

    [Fact]
    public async Task AfterClosing_NewScoresForThatSeasonAreRejected()
    {
        var key = await _data.CreateLeaderboardAsync();
        var player = (await _data.CreatePlayersAsync(1))[0];
        await _data.RecordAsync(key, player, 10);
        await _data.CloseSeasonAsync(key);

        await using var scope = factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<RecordScoreHandler>().HandleAsync(
            new RecordScoreCommand(key, player, 999, DateTimeOffset.UtcNow), Ct);

        result.Error.ShouldBe(LeaderboardErrors.SeasonClosed);
        (await _data.FinalRanksAsync(key)).Single().Value.ShouldBe(1);
    }

    [Fact]
    public async Task ClosedSeasons_CanBeReadBySeasonNumber()
    {
        var key = await _data.CreateLeaderboardAsync();
        var p = await _data.CreatePlayersAsync(2);
        await _data.RecordAsync(key, p[0], 10);
        await _data.RecordAsync(key, p[1], 20);
        await _data.CloseSeasonAsync(key);

        var page = await factory.CreateClient().GetFromJsonAsync<LeaderboardPage>(
            $"/api/v1/leaderboards/{key}?season=1", LeaderboardTestData.Json, Ct);

        page!.Season.Status.ShouldBe(SeasonStatus.Closed);
        page.Entries.Select(e => e.PlayerId).ShouldBe([p[1], p[0]]);
    }
}
