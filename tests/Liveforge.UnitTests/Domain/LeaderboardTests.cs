using Liveforge.Domain.Leaderboards;

namespace Liveforge.UnitTests.Domain;

public sealed class LeaderboardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static Leaderboard Create(SortOrder order) =>
        Leaderboard.Create(LeaderboardKey.Create("endless-run").Value, "Endless Run", order, ResetSchedule.Weekly, Now).Value;

    [Theory]
    [InlineData(SortOrder.HigherIsBetter, 101, 100, true)]
    [InlineData(SortOrder.HigherIsBetter, 100, 100, false)]
    [InlineData(SortOrder.LowerIsBetter, 99, 100, true)]
    [InlineData(SortOrder.LowerIsBetter, 100, 100, false)]
    public void IsImprovement_RespectsSortOrderAndKeepsTiesForTheEarlierScore(SortOrder order, long candidate, long current, bool expected)
    {
        Create(order).IsImprovement(candidate, current).ShouldBe(expected);
    }

    [Theory]
    [InlineData("endless-run", true)]
    [InlineData("mode2", true)]
    [InlineData("Endless", false)]
    [InlineData("a--b", false)]
    [InlineData("-run", false)]
    [InlineData("ab", false)]
    public void Key_Validation(string key, bool expected)
    {
        LeaderboardKey.Create(key).IsSuccess.ShouldBe(expected);
    }

    [Fact]
    public void Season_OpensActiveAndEndsAtItsWindowEnd()
    {
        var leaderboard = Create(SortOrder.HigherIsBetter);
        var window = leaderboard.SeasonWindowAt(Now);

        var season = Season.Open(leaderboard, 1, window, Now);

        season.IsClosed.ShouldBeFalse();
        season.HasEnded(window.EndsAt.AddTicks(-1)).ShouldBeFalse();
        season.HasEnded(window.EndsAt).ShouldBeTrue();
    }
}
