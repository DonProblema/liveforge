using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;

namespace Liveforge.UnitTests.Domain;

public sealed class DuelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan StartWithin = TimeSpan.FromSeconds(60);

    private readonly Leaderboard _leaderboard = Board(SortOrder.HigherIsBetter);
    private readonly Guid _ada = Guid.CreateVersion7();
    private readonly Guid _bo = Guid.CreateVersion7();
    private readonly List<MatchSession> _matches = [];

    [Fact]
    public void ANewDuel_AwaitsBothPlayers_UntilTheStartDeadline()
    {
        var duel = NewDuel();

        duel.AwaitsStartBy(_ada, Now + StartWithin).ShouldBeTrue();
        duel.AwaitsStartBy(_ada, Now + StartWithin + TimeSpan.FromTicks(1)).ShouldBeFalse();
        duel.AwaitsStartBy(Guid.NewGuid(), Now).ShouldBeFalse();
        duel.OpponentOf(_ada).PlayerId.ShouldBe(_bo);
    }

    [Fact]
    public void Starting_IsOneAttemptPerPlayer_InTime_AndOnlyForItsPlayers()
    {
        var duel = NewDuel();
        duel.Start(_ada, Guid.NewGuid(), Now).IsSuccess.ShouldBeTrue();

        duel.Start(_ada, Guid.NewGuid(), Now).Error.ShouldBe(DuelErrors.AlreadyPlayed);
        duel.Start(_bo, Guid.NewGuid(), Now + StartWithin + TimeSpan.FromSeconds(1)).Error.ShouldBe(DuelErrors.StartExpired);
        duel.Start(Guid.NewGuid(), Guid.NewGuid(), Now).Error.ShouldBe(DuelErrors.NotFound);
    }

    [Theory]
    [InlineData(SortOrder.HigherIsBetter, 200, 100, DuelResult.Win, DuelResult.Loss)]
    [InlineData(SortOrder.LowerIsBetter, 200, 100, DuelResult.Loss, DuelResult.Win)]
    [InlineData(SortOrder.HigherIsBetter, 100, 100, DuelResult.Draw, DuelResult.Draw)]
    [InlineData(SortOrder.HigherIsBetter, 0, 100, DuelResult.Loss, DuelResult.Win)]
    public void TheBetterScoreWins_InTheModesOwnOrder(SortOrder order, long ada, long bo, DuelResult adaResult, DuelResult boResult)
    {
        var board = Board(order);
        var duel = NewDuel();
        Play(duel, _ada, ada, board);
        Play(duel, _bo, bo, board);

        duel.TrySettle(board, _matches, Now.AddMinutes(1)).ShouldBeTrue();

        duel.Status.ShouldBe(DuelStatus.Settled);
        (duel.Find(_ada)!.Result, duel.Find(_bo)!.Result).ShouldBe((adaResult, boResult));
        (duel.Find(_ada)!.Score, duel.Find(_bo)!.Score).ShouldBe((ada, bo));
        duel.TrySettle(board, _matches, Now.AddMinutes(2)).ShouldBeFalse();
    }

    [Fact]
    public void ADuel_IsNotSettled_WhileSomebodyCanStillPlay()
    {
        var duel = NewDuel();
        Play(duel, _ada, 100, _leaderboard);

        // Bo can still start, then can still submit.
        duel.TrySettle(_leaderboard, _matches, Now + StartWithin).ShouldBeFalse();
        var match = Start(duel, _bo, _leaderboard);
        duel.TrySettle(_leaderboard, _matches, match.ExpiresAt).ShouldBeFalse();
        duel.TrySettle(_leaderboard, _matches, match.ExpiresAt + Duel.SettlementGrace).ShouldBeFalse();
        duel.Status.ShouldBe(DuelStatus.Open);

        // Bo abandoned it: the match expired without a result.
        duel.TrySettle(_leaderboard, _matches, match.ExpiresAt + Duel.SettlementGrace + TimeSpan.FromSeconds(1)).ShouldBeTrue();
        (duel.Find(_ada)!.Result, duel.Find(_bo)!.Result).ShouldBe((DuelResult.Win, DuelResult.Loss));
    }

    [Fact]
    public void ANoShow_Loses()
    {
        var duel = NewDuel();
        Play(duel, _bo, 1, _leaderboard);

        duel.TrySettle(_leaderboard, _matches, Now.AddMinutes(2)).ShouldBeTrue();

        (duel.Find(_ada)!.Result, duel.Find(_bo)!.Result).ShouldBe((DuelResult.Loss, DuelResult.Win));
    }

    [Fact]
    public void AnImplausibleScore_CountsAsNoScore()
    {
        var duel = NewDuel();
        Play(duel, _ada, 1, _leaderboard);
        var cheat = Start(duel, _bo, _leaderboard);
        cheat.Submit(999_999, _leaderboard.Rules, Now.AddMilliseconds(1)).IsSuccess.ShouldBeFalse();

        duel.TrySettle(_leaderboard, _matches, Now.AddSeconds(10)).ShouldBeTrue();

        duel.Find(_bo)!.Result.ShouldBe(DuelResult.Loss);
        duel.Find(_bo)!.Score.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivingUp_LosesAsSoonAsTheOpponentHasAScore(bool afterStarting)
    {
        var duel = NewDuel();
        var match = afterStarting ? Start(duel, _ada, _leaderboard) : null;

        duel.Forfeit(_ada, match, Now.AddSeconds(5)).IsSuccess.ShouldBeTrue();
        duel.Forfeit(_ada, match, Now.AddSeconds(6)).IsSuccess.ShouldBeTrue();
        duel.Find(_ada)!.ForfeitedAt.ShouldBe(Now.AddSeconds(5));

        // It does not hand the opponent a win they did not play for.
        duel.TrySettle(_leaderboard, _matches, Now.AddSeconds(10)).ShouldBeFalse();
        Play(duel, _bo, 0, _leaderboard);
        duel.TrySettle(_leaderboard, _matches, Now.AddSeconds(31)).ShouldBeTrue();
        (duel.Find(_ada)!.Result, duel.Find(_bo)!.Result).ShouldBe((DuelResult.Loss, DuelResult.Win));
    }

    [Fact]
    public void AScoreThatArrivesAfterGivingUp_DoesNotCount()
    {
        var duel = NewDuel();
        var match = Start(duel, _ada, _leaderboard);
        duel.Forfeit(_ada, match, Now.AddSeconds(5));
        match.Submit(9_999, _leaderboard.Rules, Now.AddSeconds(6)).IsSuccess.ShouldBeTrue();
        Play(duel, _bo, 1, _leaderboard);

        duel.TrySettle(_leaderboard, _matches, Now.AddSeconds(31)).ShouldBeTrue();

        (duel.Find(_ada)!.Score, duel.Find(_ada)!.Result).ShouldBe((null, DuelResult.Loss));
    }

    [Fact]
    public void WhenBothGiveUp_ThereIsNoContest_AtOnce()
    {
        var duel = NewDuel();
        duel.Forfeit(_ada, null, Now);
        duel.Forfeit(_bo, null, Now);

        duel.TrySettle(_leaderboard, _matches, Now).ShouldBeTrue();

        duel.Players.ShouldAllBe(p => p.Result == DuelResult.NoContest);
    }

    [Fact]
    public void AfterGivingUp_ThePlayerCannotStart()
    {
        var duel = NewDuel();
        duel.Forfeit(_ada, null, Now);

        duel.AwaitsStartBy(_ada, Now).ShouldBeFalse();
        duel.AwaitsStartBy(_bo, Now).ShouldBeTrue();
        duel.Start(_ada, Guid.NewGuid(), Now).Error.ShouldBe(DuelErrors.Forfeited);
    }

    [Fact]
    public void GivingUp_IsTooLate_OnceThePlayersPartIsOver_AndOnlyForItsPlayers()
    {
        var duel = NewDuel();
        Play(duel, _ada, 100, _leaderboard);

        duel.Forfeit(_ada, _matches[0], Now.AddSeconds(40)).Error.ShouldBe(DuelErrors.NothingToForfeit);
        duel.Forfeit(_bo, null, Now.AddMinutes(2)).Error.ShouldBe(DuelErrors.NothingToForfeit);
        duel.Forfeit(Guid.NewGuid(), null, Now).Error.ShouldBe(DuelErrors.NotFound);

        duel.TrySettle(_leaderboard, _matches, Now.AddMinutes(2)).ShouldBeTrue();
        duel.Forfeit(_bo, null, Now).Error.ShouldBe(DuelErrors.NothingToForfeit);
    }

    [Fact]
    public void WhenNobodyPlays_ThereIsNoContest_AndNoRatingMoves()
    {
        var duel = NewDuel();
        duel.TrySettle(_leaderboard, _matches, Now.AddMinutes(2)).ShouldBeTrue();
        var rating = PlayerRating.Start(_ada, _leaderboard.Id);

        duel.ApplyTo(rating, Now);

        duel.Players.ShouldAllBe(p => p.Result == DuelResult.NoContest && p.RatingChange == null);
        (rating.Rating, rating.Duels).ShouldBe((Elo.InitialRating, 0));
    }

    [Fact]
    public void RatingsMove_ByTheLevelsThePlayersWerePairedWith_FromTheirCurrentOnes()
    {
        var duel = NewDuel(adaRating: 1000, boRating: 1400);
        Play(duel, _ada, 2, _leaderboard);
        Play(duel, _bo, 1, _leaderboard);
        duel.TrySettle(_leaderboard, _matches, Now.AddMinutes(1));

        // Another duel moved Ada's rating since they were paired.
        var rating = PlayerRating.Start(_ada, _leaderboard.Id);
        rating.Record(DuelResult.Win, 1000, 1000, Now);

        duel.ApplyTo(rating, Now);

        duel.Find(_ada)!.RatingChange.ShouldBe(36); // 40 · (1 - 1/11)
        rating.Rating.ShouldBe(1056);
    }

    [Fact]
    public void AnUnsettledDuel_CannotMoveRatings() =>
        Should.Throw<InvalidOperationException>(() => NewDuel().ApplyTo(PlayerRating.Start(_ada, _leaderboard.Id), Now));

    [Fact]
    public void APlayer_CannotDuelThemselves() =>
        Should.Throw<ArgumentException>(() => Duel.Create(Guid.NewGuid(), _leaderboard.Id, Waiting(_ada, 1000), Waiting(_ada, 1000), Now, StartWithin));

    private Duel NewDuel(int adaRating = 1000, int boRating = 1000) =>
        Duel.Create(Guid.NewGuid(), _leaderboard.Id, Waiting(_ada, adaRating), Waiting(_bo, boRating), Now, StartWithin);

    private static WaitingPlayer Waiting(Guid playerId, int rating) => new(Guid.NewGuid(), playerId, rating, Now);

    private MatchSession Start(Duel duel, Guid playerId, Leaderboard board)
    {
        var match = MatchSession.Start(playerId, board, MatchSignature.NewKey(), Now);
        duel.Start(playerId, match.Id, Now).IsSuccess.ShouldBeTrue();
        _matches.Add(match);
        return match;
    }

    private void Play(Duel duel, Guid playerId, long score, Leaderboard board) =>
        Start(duel, playerId, board).Submit(score, board.Rules, Now.AddSeconds(30)).IsSuccess.ShouldBeTrue();

    private static Leaderboard Board(SortOrder order) =>
        Leaderboard.Create(LeaderboardKey.Create("duel-test").Value, "Duel test", order, ResetSchedule.Weekly, Now).Value;
}
