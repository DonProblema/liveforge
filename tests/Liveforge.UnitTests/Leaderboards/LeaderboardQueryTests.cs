using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;

namespace Liveforge.UnitTests.Leaderboards;

public sealed class LeaderboardQueryTests
{
    private readonly LeaderboardsTestContext _context = new();

    private async Task<List<Guid>> SeedAsync(int players)
    {
        _context.AddLeaderboard();
        var ids = new List<Guid>();
        for (var i = 1; i <= players; i++)
        {
            var id = _context.AddPlayer($"Player {i:D2}");
            ids.Add(id);
            await _context.RecordAsync(id, score: 1000 - i); // Player 01 is first.
        }

        return ids;
    }

    [Fact]
    public async Task Top_ReturnsRowsInRankOrderWithDisplayNames()
    {
        await SeedAsync(5);

        var page = (await _context.GetLeaderboard().HandleAsync(new GetLeaderboardQuery("endless-run", Top: 3), CancellationToken.None)).Value;

        page.Entries.Select(e => (e.Rank, e.DisplayName, e.Score))
            .ShouldBe([(1, "Player 01", 999L), (2, "Player 02", 998L), (3, "Player 03", 997L)]);
        page.Season.Number.ShouldBe(1);
    }

    [Fact]
    public async Task Standing_ReturnsThePlayerAndUpToRangeRowsOnEachSide()
    {
        var players = await SeedAsync(20);

        var standing = (await _context.GetStanding().HandleAsync(
            new GetPlayerStandingQuery("endless-run", players[9], Range: 5), CancellationToken.None)).Value;

        standing.Player.Rank.ShouldBe(10);
        standing.Neighbours.Select(n => n.Rank).ShouldBe(Enumerable.Range(5, 11));
    }

    [Fact]
    public async Task Standing_NearTheTop_IsClippedInsteadOfShifted()
    {
        var players = await SeedAsync(20);

        var standing = (await _context.GetStanding().HandleAsync(
            new GetPlayerStandingQuery("endless-run", players[1], Range: 5), CancellationToken.None)).Value;

        standing.Neighbours.Select(n => n.Rank).ShouldBe(Enumerable.Range(1, 7));
    }

    [Fact]
    public async Task Standing_ForAPlayerWithoutAScore_IsNotRanked()
    {
        await SeedAsync(3);

        var result = await _context.GetStanding().HandleAsync(
            new GetPlayerStandingQuery("endless-run", Guid.CreateVersion7()), CancellationToken.None);

        result.Error.ShouldBe(LeaderboardErrors.PlayerNotRanked);
    }

    [Fact]
    public async Task WhenRedisIsDown_ReadsFallBackToPostgresWithTheSameRanks()
    {
        await SeedAsync(5);
        _context.Rankings.IsDown = true;

        var page = (await _context.GetLeaderboard().HandleAsync(new GetLeaderboardQuery("endless-run", Top: 5), CancellationToken.None)).Value;

        page.Entries.Select(e => e.Rank).ShouldBe([1, 2, 3, 4, 5]);
        _context.Entries.Reads.ShouldBe(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(LeaderboardQueryLimits.MaxTop + 1)]
    public async Task Top_OutOfRange_IsRejected(int top)
    {
        _context.AddLeaderboard();

        var result = await _context.GetLeaderboard().HandleAsync(new GetLeaderboardQuery("endless-run", top), CancellationToken.None);

        result.Error.ShouldBe(LeaderboardQueryContext.InvalidTop);
    }
}
