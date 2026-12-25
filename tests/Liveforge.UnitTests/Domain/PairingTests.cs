using Liveforge.Domain.Matchmaking;

namespace Liveforge.UnitTests.Domain;

public sealed class PairingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly RatingWindow Window = new(Initial: 50, GrowthPerSecond: 10, Max: 400);

    [Theory]
    [InlineData(-5, 50)] // Another instance's clock may be slightly ahead.
    [InlineData(0, 50)]
    [InlineData(0.9, 50)]
    [InlineData(10, 150)]
    [InlineData(35, 400)]
    [InlineData(3_600, 400)]
    public void Window_GrowsWithTheWait_UpToItsMaximum(double waitedSeconds, int expected) =>
        Window.After(TimeSpan.FromSeconds(waitedSeconds)).ShouldBe(expected);

    [Fact]
    public void PlayersOfSimilarLevel_ArePairedAtOnce()
    {
        var (a, b) = (Player(1000), Player(1050));

        Match(a, b).ShouldHaveSingleItem().RatingGap.ShouldBe(50);
    }

    [Fact]
    public void PlayersTooFarApart_Wait_UntilBothWindowsReach()
    {
        Match(Player(1000), Player(1151, waited: 10)).ShouldBeEmpty();

        // 10 s of waiting widens the window to 150, but only for the one who waited.
        Match(Player(1000), Player(1150, waited: 10)).ShouldBeEmpty();
        Match(Player(1000, waited: 10), Player(1150, waited: 10)).ShouldHaveSingleItem();
    }

    [Fact]
    public void NobodyIsPairedBeyondTheMaximumGap_HoweverLongTheyWait() =>
        Match(Player(1000, waited: 3_600), Player(1401, waited: 3_600)).ShouldBeEmpty();

    [Fact]
    public void TheClosestOpponentIsChosen()
    {
        var seeker = Player(1000, waited: 5);
        var close = Player(990);
        var further = Player(1040);

        var pair = Match(further, seeker, close).ShouldHaveSingleItem();

        pair.ShouldBe(new Pair(seeker, close));
    }

    [Fact]
    public void WhoeverWaitedLongest_ChoosesFirst()
    {
        // 1040 is the best opponent for both; the one who waited longer gets them.
        var patient = Player(1000, waited: 3);
        var recent = Player(1050, waited: 1);
        var contested = Player(1040);

        Match(recent, contested, patient).ShouldHaveSingleItem().ShouldBe(new Pair(patient, contested));
    }

    [Fact]
    public void BetweenEquallyCloseOpponents_TheOneWhoWaitedLonger_IsChosen()
    {
        var seeker = Player(1000, waited: 9);
        var below = Player(980, waited: 1);
        var above = Player(1020, waited: 4);
        var sameAsAbove = Player(1020, waited: 2);

        Match(below, sameAsAbove, above, seeker)[0].ShouldBe(new Pair(seeker, above));
    }

    [Fact]
    public void AnOddPlayerOut_KeepsWaiting()
    {
        var newest = Player(1000);

        var pairs = Match(Player(1000, waited: 2), newest, Player(1000, waited: 1));

        pairs.ShouldHaveSingleItem();
        pairs.SelectMany(p => new[] { p.First, p.Second }).ShouldNotContain(newest);
    }

    [Fact]
    public void EmptyAndSinglePlayerQueues_HaveNoPairs()
    {
        Match().ShouldBeEmpty();
        Match(Player(1000)).ShouldBeEmpty();
    }

    [Fact]
    public void ABigQueue_IsPairedWithinTheRules_WithNobodyUsedTwice()
    {
        var random = new Random(20261224);
        var players = Enumerable.Range(0, 2_000).Select(_ => Player(random.Next(600, 1_800), random.Next(0, 60))).ToArray();

        var pairs = Match(players);

        var used = pairs.SelectMany(p => new[] { p.First.PlayerId, p.Second.PlayerId }).ToList();
        used.ShouldBeUnique();
        pairs.ShouldAllBe(p => p.RatingGap <= WindowOf(p.First) && p.RatingGap <= WindowOf(p.Second));

        // Nobody is left waiting next to an opponent they could have had.
        var left = players.Where(p => !used.Contains(p.PlayerId)).ToList();
        left.ShouldAllBe(a => left.All(b => a == b || Math.Abs(a.Rating - b.Rating) > Math.Min(WindowOf(a), WindowOf(b))));
    }

    private static int WindowOf(WaitingPlayer player) => Window.After(Now - player.QueuedAt);

    private static IReadOnlyList<Pair> Match(params WaitingPlayer[] waiting) => Pairing.Match(waiting, Window, Now);

    private static WaitingPlayer Player(int rating, double waited = 0) =>
        new(Guid.NewGuid(), Guid.NewGuid(), rating, Now - TimeSpan.FromSeconds(waited));
}
