using Liveforge.Domain.Matchmaking;

namespace Liveforge.UnitTests.Domain;

public sealed class RatingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ExpectedScore_IsEvenForEquals_AndTenToOneAt400Points()
    {
        Elo.ExpectedScore(1200, 1200).ShouldBe(0.5);
        Elo.ExpectedScore(1400, 1000).ShouldBe(10.0 / 11, tolerance: 1e-9);
        (Elo.ExpectedScore(1310, 1100) + Elo.ExpectedScore(1100, 1310)).ShouldBe(1, tolerance: 1e-9);
    }

    [Theory]
    [InlineData(1000, 1000, DuelResult.Win, 10)]
    [InlineData(1000, 1000, DuelResult.Loss, -10)]
    [InlineData(1000, 1000, DuelResult.Draw, 0)]
    [InlineData(1000, 1400, DuelResult.Win, 18)] // An upset is worth a lot...
    [InlineData(1400, 1000, DuelResult.Win, 2)] // ...and the expected result almost nothing.
    [InlineData(1400, 1000, DuelResult.Draw, -8)]
    public void Change_IsProportionalToTheSurprise(int rating, int opponent, DuelResult result, int expected) =>
        Elo.Change(rating, opponent, result, kFactor: 20).ShouldBe(expected);

    [Fact]
    public void ADuelWithoutAContest_CannotBeRated() =>
        Should.Throw<ArgumentOutOfRangeException>(() => Elo.Change(1000, 1000, DuelResult.NoContest, 20));

    [Fact]
    public void ANewRating_MovesTwiceAsFast_ForItsFirstDuels()
    {
        var rating = PlayerRating.Start(Guid.NewGuid(), Guid.NewGuid());
        rating.Rating.ShouldBe(Elo.InitialRating);

        for (var i = 0; i < PlayerRating.ProvisionalDuels; i++)
        {
            rating.IsProvisional.ShouldBeTrue();
            rating.Record(i % 2 == 0 ? DuelResult.Win : DuelResult.Loss, 1000, 1000, Now).ShouldBe(i % 2 == 0 ? 20 : -20);
        }

        rating.IsProvisional.ShouldBeFalse();
        rating.Record(DuelResult.Win, 1000, 1000, Now).ShouldBe(10);
        (rating.Wins, rating.Losses, rating.Draws, rating.Rating).ShouldBe((6, 5, 0, 1010));
    }

    [Fact]
    public void ARating_NeverGoesBelowTheMinimum_AndReportsWhatItReallyLost()
    {
        var rating = PlayerRating.Start(Guid.NewGuid(), Guid.NewGuid());
        while (rating.Rating > 15)
        {
            rating.Record(DuelResult.Loss, 1000, 1000, Now);
        }

        var before = rating.Rating;
        while (rating.Rating > Elo.MinRating)
        {
            before = rating.Rating;
            rating.Record(DuelResult.Loss, 1000, 1000, Now).ShouldBe(rating.Rating - before);
        }

        rating.Record(DuelResult.Loss, 1000, 1000, Now).ShouldBe(0);
    }
}
