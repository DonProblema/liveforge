using Liveforge.Domain.Leaderboards;

namespace Liveforge.UnitTests.Domain;

public sealed class RankingScoreTests
{
    private static readonly DateTimeOffset SeasonStart = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static double Encode(SortOrder order, long score, double hoursIntoSeason) =>
        RankingScore.Encode(order, score, SeasonStart.AddHours(hoursIntoSeason), SeasonStart);

    [Fact]
    public void HigherIsBetter_HigherScoreEncodesHigher()
    {
        Encode(SortOrder.HigherIsBetter, 101, 700).ShouldBeGreaterThan(Encode(SortOrder.HigherIsBetter, 100, 0));
    }

    [Fact]
    public void HigherIsBetter_OnATie_TheEarlierScoreEncodesHigher()
    {
        Encode(SortOrder.HigherIsBetter, 100, 1).ShouldBeGreaterThan(Encode(SortOrder.HigherIsBetter, 100, 2));
    }

    [Fact]
    public void LowerIsBetter_LowerScoreEncodesLower_AndTiesFavourTheEarlierScore()
    {
        Encode(SortOrder.LowerIsBetter, 99, 700).ShouldBeLessThan(Encode(SortOrder.LowerIsBetter, 100, 0));
        Encode(SortOrder.LowerIsBetter, 100, 1).ShouldBeLessThan(Encode(SortOrder.LowerIsBetter, 100, 2));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(123_456_789L)]
    [InlineData(RankingScore.MaxScore)]
    public void Decode_RecoversTheExactScore_AcrossTheWholeRange(long score)
    {
        var lastSecondOfALongMonth = 31 * 24 - 0.001;

        RankingScore.Decode(Encode(SortOrder.HigherIsBetter, score, lastSecondOfALongMonth)).ShouldBe(score);
        RankingScore.Decode(Encode(SortOrder.LowerIsBetter, score, lastSecondOfALongMonth)).ShouldBe(score);
    }

    [Fact]
    public void Encode_StaysWithinTheExactIntegerRangeOfADouble()
    {
        Encode(SortOrder.LowerIsBetter, RankingScore.MaxScore, 48 * 24).ShouldBeLessThan(Math.Pow(2, 53));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(RankingScore.MaxScore + 1)]
    public void Encode_RejectsOutOfRangeScores(long score)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Encode(SortOrder.HigherIsBetter, score, 0));
    }
}
