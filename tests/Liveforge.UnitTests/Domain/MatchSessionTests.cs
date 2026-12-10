using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;

namespace Liveforge.UnitTests.Domain;

public sealed class MatchSessionTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static readonly ScoreRules Rules = ScoreRules.Create(
        0, 10_000, maxScorePerSecond: 10, scoreIsRunTimeMilliseconds: false,
        minMatchDuration: TimeSpan.FromSeconds(30), maxMatchDuration: TimeSpan.FromMinutes(10)).Value;

    private static MatchSession NewMatch()
    {
        var leaderboard = Leaderboard.Create(
            LeaderboardKey.Create("endless-run").Value, "Endless", SortOrder.HigherIsBetter, ResetSchedule.Weekly, Start, Rules).Value;
        return MatchSession.Start(Guid.CreateVersion7(), leaderboard, MatchSignature.NewKey(), Start);
    }

    [Fact]
    public void Start_ExpiresAfterTheModesMaximumDuration()
    {
        var match = NewMatch();

        match.Status.ShouldBe(MatchStatus.Open);
        match.ExpiresAt.ShouldBe(Start.AddMinutes(10));
        match.SigningKey.Length.ShouldBe(MatchSignature.KeyBytes);
    }

    [Fact]
    public void PlausibleResult_IsAcceptedOnce()
    {
        var match = NewMatch();

        match.Submit(500, Rules, Start.AddMinutes(2)).IsSuccess.ShouldBeTrue();

        match.Status.ShouldBe(MatchStatus.Submitted);
        match.Score.ShouldBe(500);
        match.SubmittedAt.ShouldBe(Start.AddMinutes(2));
        match.Submit(600, Rules, Start.AddMinutes(3)).Error.ShouldBe(MatchErrors.AlreadySubmitted);
    }

    [Fact]
    public void SameResultAgain_IsRecognisedAsARetry()
    {
        var match = NewMatch();
        match.Submit(500, Rules, Start.AddMinutes(2));

        match.IsRetryOf(500).ShouldBeTrue();
        match.IsRetryOf(501).ShouldBeFalse();
    }

    [Fact]
    public void ImplausibleResult_RejectsTheMatchForGood()
    {
        var match = NewMatch();

        match.Submit(5_000, Rules, Start.AddMinutes(1)).Error.ShouldBe(MatchErrors.ScoreRateTooHigh);

        match.Status.ShouldBe(MatchStatus.Rejected);
        match.RejectionCode.ShouldBe(MatchErrors.ScoreRateTooHigh.Code);
        match.IsRetryOf(5_000).ShouldBeFalse();
        match.Submit(100, Rules, Start.AddMinutes(2)).Error.ShouldBe(MatchErrors.AlreadySubmitted);
    }

    [Fact]
    public void LateResult_IsRejectedAsExpired_AndLeavesTheMatchOpen()
    {
        var match = NewMatch();

        match.Submit(100, Rules, Start.AddMinutes(10).AddTicks(1)).Error.ShouldBe(MatchErrors.Expired);

        match.Status.ShouldBe(MatchStatus.Open);
    }

    [Fact]
    public void OnlySubmittedMatchesCanBeRecorded()
    {
        var match = NewMatch();
        Should.Throw<InvalidOperationException>(() => match.MarkRecorded(1, true));

        match.Submit(500, Rules, Start.AddMinutes(2));
        match.MarkRecorded(3, true);

        match.IsRecorded.ShouldBeTrue();
        match.SeasonNumber.ShouldBe(3);
    }
}
