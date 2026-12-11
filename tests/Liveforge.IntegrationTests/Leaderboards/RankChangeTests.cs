using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.IntegrationTests.Leaderboards;

/// <summary>The Redis store reports how a better score moved the ranking: what live notifications are built on.</summary>
public sealed class RankChangeTests(LiveforgeApiFactory factory)
{
    private readonly LeaderboardTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<RankChange?> RecordAsync(Season season, SortOrder sortOrder, Guid playerId, long score, int maxOvertaken = 5)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRankingStore>()
            .RecordAsync(season, sortOrder, playerId, score, DateTimeOffset.UtcNow, maxOvertaken, Ct);
    }

    /// <summary>A board with the given scores whose ranking is fully loaded (a read triggers the load).</summary>
    private async Task<(Season Season, List<Guid> Players)> BoardAsync(SortOrder sortOrder, params long[] scores)
    {
        var key = await _data.CreateLeaderboardAsync(sortOrder);
        var players = await _data.CreatePlayersAsync(scores.Length + 2);
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        for (var i = 0; i < scores.Length; i++)
        {
            await _data.RecordAsync(key, players[i], scores[i], at.AddSeconds(i));
        }

        var season = await _data.CurrentSeasonAsync(key);
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRankingStore>().GetRangeAsync(season, sortOrder, 0, 1, Ct);
        return (season, players);
    }

    [Fact]
    public async Task MovingUp_ReportsBothRanks_AndEveryonePassed()
    {
        var (season, p) = await BoardAsync(SortOrder.HigherIsBetter, 900, 700, 500, 300);

        var change = await RecordAsync(season, SortOrder.HigherIsBetter, p[3], 800);

        change.ShouldNotBeNull();
        change.PreviousRank.ShouldBe(4);
        change.Rank.ShouldBe(2);
        change.Overtaken.ShouldBe([new RankedEntry(3, p[1], 700), new RankedEntry(4, p[2], 500)]);
    }

    [Fact]
    public async Task Newcomer_HasNoPreviousRank_AndOnlyTheNearestOvertakenAreReported()
    {
        var (season, p) = await BoardAsync(SortOrder.HigherIsBetter, 900, 700, 500);

        var change = await RecordAsync(season, SortOrder.HigherIsBetter, p[3], 1_000, maxOvertaken: 2);

        change.ShouldNotBeNull();
        change.PreviousRank.ShouldBeNull();
        change.Rank.ShouldBe(1);
        change.Overtaken.ShouldBe([new RankedEntry(2, p[0], 900), new RankedEntry(3, p[1], 700)]);
    }

    [Fact]
    public async Task ImprovingWithoutPassingAnyone_ReportsTheRank_WithNoOneOvertaken()
    {
        var (season, p) = await BoardAsync(SortOrder.HigherIsBetter, 900, 500);

        var change = await RecordAsync(season, SortOrder.HigherIsBetter, p[1], 600);

        change.ShouldBe(new RankChange(2, 2, []), new RankChangeComparer());
    }

    [Fact]
    public async Task AScoreThatIsNotBetter_ChangesNothing()
    {
        var (season, p) = await BoardAsync(SortOrder.HigherIsBetter, 900, 500);

        (await RecordAsync(season, SortOrder.HigherIsBetter, p[0], 800)).ShouldBeNull();
        (await RecordAsync(season, SortOrder.HigherIsBetter, p[0], 900)).ShouldBeNull();
    }

    [Fact]
    public async Task LowerIsBetter_ALowerTimeOvertakes()
    {
        var (season, p) = await BoardAsync(SortOrder.LowerIsBetter, 30_000, 40_000);

        var change = await RecordAsync(season, SortOrder.LowerIsBetter, p[1], 25_000);

        change.ShouldNotBeNull();
        change.PreviousRank.ShouldBe(2);
        change.Rank.ShouldBe(1);
        change.Overtaken.ShouldBe([new RankedEntry(2, p[0], 30_000)]);
    }

    [Fact]
    public async Task WhileTheRankingIsNotLoaded_TheScoreIsRecordedButNoRanksAreReported()
    {
        var key = await _data.CreateLeaderboardAsync();
        var p = await _data.CreatePlayersAsync(1);
        await _data.RecordAsync(key, p[0], 100); // creates the season; nothing has read the ranking yet
        var season = await _data.CurrentSeasonAsync(key);

        (await RecordAsync(season, SortOrder.HigherIsBetter, p[0], 200)).ShouldBeNull();
    }

    private sealed class RankChangeComparer : IEqualityComparer<RankChange?>
    {
        public bool Equals(RankChange? x, RankChange? y) =>
            x is not null && y is not null && x.PreviousRank == y.PreviousRank && x.Rank == y.Rank && x.Overtaken.SequenceEqual(y.Overtaken);

        public int GetHashCode(RankChange? obj) => obj?.Rank ?? 0;
    }
}
