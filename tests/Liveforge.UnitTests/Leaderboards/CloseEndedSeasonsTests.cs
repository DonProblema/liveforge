namespace Liveforge.UnitTests.Leaderboards;

public sealed class CloseEndedSeasonsTests
{
    private readonly LeaderboardsTestContext _context = new();

    [Fact]
    public async Task ClosesOnlySeasonsWhoseWindowIsOver_AndRetiresTheirRanking()
    {
        _context.AddLeaderboard();
        await _context.RecordAsync(_context.AddPlayer("Ana"), 100);

        (await _context.CloseEndedSeasons().HandleAsync(CancellationToken.None)).ShouldBe(0);

        _context.Clock.Advance(TimeSpan.FromDays(7));
        (await _context.CloseEndedSeasons().HandleAsync(CancellationToken.None)).ShouldBe(1);
        _context.Rankings.RetiredSeasons.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task WhenRedisIsDown_TheSeasonIsStillClosed()
    {
        _context.AddLeaderboard();
        await _context.RecordAsync(_context.AddPlayer("Ana"), 100);
        _context.Clock.Advance(TimeSpan.FromDays(7));
        _context.Rankings.IsDown = true;

        (await _context.CloseEndedSeasons().HandleAsync(CancellationToken.None)).ShouldBe(1);
        _context.Entries.ClosedSeasons.ShouldHaveSingleItem();
    }
}
