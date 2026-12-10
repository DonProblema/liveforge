using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;

namespace Liveforge.UnitTests.Domain;

public sealed class ScoreRulesTests
{
    private static readonly ScoreRules EndlessRun = ScoreRules.Create(
        minScore: 0, maxScore: 1_000_000, maxScorePerSecond: 100, scoreIsRunTimeMilliseconds: false,
        minMatchDuration: TimeSpan.FromSeconds(10), maxMatchDuration: TimeSpan.FromMinutes(30)).Value;

    private static readonly ScoreRules TimeTrial = ScoreRules.Create(
        minScore: 20_000, maxScore: 3_600_000, maxScorePerSecond: null, scoreIsRunTimeMilliseconds: true,
        minMatchDuration: TimeSpan.FromSeconds(20), maxMatchDuration: TimeSpan.FromHours(1)).Value;

    [Fact]
    public void PlausibleScore_Passes() =>
        EndlessRun.Check(5_000, TimeSpan.FromMinutes(2)).IsSuccess.ShouldBeTrue();

    [Fact]
    public void MatchShorterThanTheMinimum_IsRejected() =>
        EndlessRun.Check(10, TimeSpan.FromSeconds(9)).Error.ShouldBe(MatchErrors.MatchTooShort);

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    public void ScoreOutsideTheRange_IsRejected(long score) =>
        EndlessRun.Check(score, TimeSpan.FromMinutes(29)).Error.ShouldBe(MatchErrors.ScoreOutOfRange);

    [Fact]
    public void ScoreRateIsMeasuredAgainstTheServerDuration()
    {
        EndlessRun.Check(6_000, TimeSpan.FromSeconds(60)).IsSuccess.ShouldBeTrue();
        EndlessRun.Check(6_001, TimeSpan.FromSeconds(60)).Error.ShouldBe(MatchErrors.ScoreRateTooHigh);
    }

    [Fact]
    public void RunTimeLongerThanTheMatch_IsRejected_WithOneSecondOfTolerance()
    {
        TimeTrial.Check(61_000, TimeSpan.FromSeconds(60)).IsSuccess.ShouldBeTrue();
        TimeTrial.Check(61_001, TimeSpan.FromSeconds(60)).Error.ShouldBe(MatchErrors.RunTimeExceedsMatch);
    }

    [Fact]
    public void RunTimeBelowTheFastestPossible_IsRejected() =>
        TimeTrial.Check(19_999, TimeSpan.FromSeconds(60)).Error.ShouldBe(MatchErrors.ScoreOutOfRange);

    [Theory]
    [InlineData(-1, 10, 1, 2)]      // negative minimum
    [InlineData(10, 5, 1, 2)]       // max below min
    [InlineData(0, 10, 5, 5)]       // max duration not above min duration
    [InlineData(0, 10, 1, 60 * 25)] // longer than a day
    public void InconsistentRules_AreRejected(long min, long max, int minDurationMinutes, int maxDurationMinutes) =>
        ScoreRules.Create(min, max, null, false, TimeSpan.FromMinutes(minDurationMinutes), TimeSpan.FromMinutes(maxDurationMinutes))
            .Error.ShouldBe(LeaderboardErrors.InvalidScoreRules);

    [Fact]
    public void ZeroOrNegativeRate_IsRejected() =>
        ScoreRules.Create(0, 10, 0, false, TimeSpan.Zero, TimeSpan.FromMinutes(1)).Error.ShouldBe(LeaderboardErrors.InvalidScoreRules);
}
