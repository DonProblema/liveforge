using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;

namespace Liveforge.UnitTests.Leaderboards;

public sealed class RecordScoreTests
{
    private readonly LeaderboardsTestContext _context = new();

    private Task<Result<RecordedScore>> RecordAsync(Guid playerId, long score, DateTimeOffset? at = null, string key = "endless-run") =>
        _context.RecordScore().HandleAsync(
            new RecordScoreCommand(key, playerId, score, at ?? _context.Clock.GetUtcNow()), CancellationToken.None);

    [Fact]
    public async Task FirstScore_OpensTheSeasonAndIsAPersonalBest()
    {
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");

        var result = await RecordAsync(player, 500);

        result.Value.ShouldBe(new RecordedScore(1, IsPersonalBest: true));
        _context.Rankings.Records.ShouldBe(1);
    }

    [Fact]
    public async Task WorseScore_IsNotAPersonalBestAndIsNotProjectedToRedis()
    {
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");
        await RecordAsync(player, 500);

        var result = await RecordAsync(player, 400);

        result.Value.IsPersonalBest.ShouldBeFalse();
        _context.Rankings.Records.ShouldBe(1);
    }

    [Fact]
    public async Task WhenRedisIsDown_TheScoreIsStillRecordedInPostgres()
    {
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");
        _context.Rankings.IsDown = true;

        var result = await RecordAsync(player, 500);

        result.Value.IsPersonalBest.ShouldBeTrue();
        _context.Entries.Ranked(_context.Seasons.Items.Single(), SortOrder.HigherIsBetter).ShouldHaveSingleItem().Score.ShouldBe(500);
    }

    [Fact]
    public async Task ANewBestThatMovedTheRanking_IsPublishedForLiveNotifications()
    {
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");
        var overtaken = new RankedEntry(3, Guid.CreateVersion7(), 450);
        var change = new RankChange(PreviousRank: 5, Rank: 2, [overtaken]);
        _context.Rankings.NextChange = change;

        await RecordAsync(player, 500);

        _context.Events.Published.ShouldHaveSingleItem().ShouldBe(new PersonalBestRecorded("endless-run", 1, player, 500, change));
    }

    [Fact]
    public async Task WhenTheRankingReportsNoMove_NothingIsPublished()
    {
        _context.AddLeaderboard();
        _context.Rankings.NextChange = null; // not better in Redis, or the ranking is still loading

        await RecordAsync(_context.AddPlayer("Ana"), 500);

        _context.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task AScoreThatIsNotAPersonalBest_IsNotPublished()
    {
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");
        await RecordAsync(player, 500);
        _context.Events.Published.Clear();
        _context.Rankings.NextChange = new RankChange(1, 1, []);

        await RecordAsync(player, 400);

        _context.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task WhenRedisIsDown_NothingIsPublished()
    {
        _context.AddLeaderboard();
        _context.Rankings.IsDown = true;
        _context.Rankings.NextChange = new RankChange(null, 1, []);

        (await RecordAsync(_context.AddPlayer("Ana"), 500)).IsSuccess.ShouldBeTrue();

        _context.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task ScoreForASeasonThatIsAlreadyOver_IsRejected()
    {
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");

        var result = await RecordAsync(player, 500, at: _context.Clock.GetUtcNow().AddDays(-8));

        result.Error.ShouldBe(LeaderboardErrors.SeasonClosed);
        _context.Seasons.Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(RankingScore.MaxScore + 1)]
    public async Task OutOfRangeScore_IsRejected(long score)
    {
        _context.AddLeaderboard();

        (await RecordAsync(_context.AddPlayer("Ana"), score)).Error.ShouldBe(LeaderboardErrors.InvalidScore);
    }

    [Fact]
    public async Task UnknownLeaderboard_IsRejected()
    {
        (await RecordAsync(Guid.CreateVersion7(), 1, key: "missing")).Error.ShouldBe(LeaderboardErrors.NotFound);
    }

    [Fact]
    public async Task SeasonClosedAfterItWasRead_IsReportedByTheWriteItself()
    {
        // The handler read (or a cache served) the season as active; the store, i.e. the database, knows better.
        _context.AddLeaderboard();
        var player = _context.AddPlayer("Ana");
        await RecordAsync(player, 100);
        _context.Entries.ClosedSeasons.Add(_context.Seasons.Items.Single().Id);

        var result = await RecordAsync(player, 900);

        result.Error.ShouldBe(LeaderboardErrors.SeasonClosed);
        _context.Rankings.Records.ShouldBe(1);
    }
}
