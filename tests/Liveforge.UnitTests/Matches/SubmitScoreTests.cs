using System.Buffers.Text;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Matches;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Liveforge.UnitTests.Accounts;
using Liveforge.UnitTests.Leaderboards;
using Microsoft.Extensions.Logging.Abstractions;

namespace Liveforge.UnitTests.Matches;

public sealed class SubmitScoreTests
{
    private static readonly ScoreRules Rules = ScoreRules.Create(
        0, 100_000, maxScorePerSecond: 50, scoreIsRunTimeMilliseconds: false,
        minMatchDuration: TimeSpan.FromSeconds(20), maxMatchDuration: TimeSpan.FromMinutes(15)).Value;

    private readonly LeaderboardsTestContext _context = new();
    private readonly InMemoryMatches _matches = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly Guid _player;

    public SubmitScoreTests()
    {
        _context.AddLeaderboard(rules: Rules);
        _player = _context.AddPlayer("Ana");
    }

    private StartMatchHandler StartHandler() => new(_context.Leaderboards, _matches, _unitOfWork, _context.Clock);

    private SubmitScoreHandler SubmitHandler() => new(
        _matches, _context.Leaderboards, _context.Seasons, _context.RecordScore(), _context.Reader, _unitOfWork, _context.Clock,
        NullLogger<SubmitScoreHandler>.Instance);

    private async Task<MatchStarted> StartAsync(Guid? player = null) =>
        (await StartHandler().HandleAsync(new StartMatchCommand("endless-run", player ?? _player), CancellationToken.None)).Value;

    private Task<Result<ScoreSubmitted>> SubmitAsync(MatchStarted match, long score, Guid? player = null, string? signature = null) =>
        SubmitHandler().HandleAsync(
            new SubmitScoreCommand(match.MatchId, player ?? _player, score, signature ?? Sign(match, score)), CancellationToken.None);

    private static string Sign(MatchStarted match, long score) =>
        MatchSignature.Compute(Base64Url.DecodeFromChars(match.SigningKey), match.MatchId, score);

    [Fact]
    public async Task Start_IssuesAKeyAndTheModesTimeLimits()
    {
        var match = await StartAsync();

        Base64Url.DecodeFromChars(match.SigningKey).Length.ShouldBe(MatchSignature.KeyBytes);
        match.ExpiresAt.ShouldBe(match.StartedAt.AddMinutes(15));
        match.MinDurationSeconds.ShouldBe(20);
    }

    [Fact]
    public async Task Start_OnAnUnknownLeaderboard_Fails()
    {
        var result = await StartHandler().HandleAsync(new StartMatchCommand("nope-mode", _player), CancellationToken.None);

        result.Error.ShouldBe(LeaderboardErrors.NotFound);
    }

    [Fact]
    public async Task PlausibleSignedResult_IsRecordedAndReturnsTheRank()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));

        var result = await SubmitAsync(match, 3_000);

        result.Value.ShouldBe(new ScoreSubmitted(match.MatchId, "endless-run", 3_000, 1, IsPersonalBest: true, Rank: 1, BestScore: 3_000));
        _matches.Items.Single().SubmittedAt.ShouldBe(_context.Clock.GetUtcNow());
    }

    [Fact]
    public async Task WorseResult_IsRecordedButReportsTheExistingBest()
    {
        var first = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));
        await SubmitAsync(first, 3_000);
        var second = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));

        var result = await SubmitAsync(second, 1_000);

        result.Value.IsPersonalBest.ShouldBeFalse();
        result.Value.BestScore.ShouldBe(3_000);
    }

    [Fact]
    public async Task WrongSignature_IsRejected_WithoutUsingUpTheMatch()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));

        (await SubmitAsync(match, 3_000, signature: Sign(match, 2_999))).Error.ShouldBe(MatchErrors.InvalidSignature);
        (await SubmitAsync(match, 3_000, signature: "")).Error.ShouldBe(MatchErrors.InvalidSignature);

        _matches.Items.Single().Status.ShouldBe(MatchStatus.Open);
        (await SubmitAsync(match, 3_000)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AnotherPlayersMatch_LooksLikeAMissingMatch()
    {
        var match = await StartAsync();
        var other = _context.AddPlayer("Bruno");
        _context.Clock.Advance(TimeSpan.FromMinutes(2));

        (await SubmitAsync(match, 100, player: other)).Error.ShouldBe(MatchErrors.NotFound);
    }

    [Fact]
    public async Task ImplausibleResult_IsRejectedAndSaved_AndNothingIsRecorded()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(1));

        var result = await SubmitAsync(match, 3_001); // 50/s × 60 s = 3000 max

        result.Error.ShouldBe(MatchErrors.ScoreRateTooHigh);
        _matches.Items.Single().Status.ShouldBe(MatchStatus.Rejected);
        _unitOfWork.Commits.ShouldBe(2); // start + rejection
        _context.Rankings.Records.ShouldBe(0);
        (await SubmitAsync(match, 10)).Error.ShouldBe(MatchErrors.AlreadySubmitted);
    }

    [Fact]
    public async Task TooEarly_IsRejected()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromSeconds(19));

        (await SubmitAsync(match, 10)).Error.ShouldBe(MatchErrors.MatchTooShort);
    }

    [Fact]
    public async Task AfterExpiry_IsRejected()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(16));

        (await SubmitAsync(match, 10)).Error.ShouldBe(MatchErrors.Expired);
    }

    [Fact]
    public async Task RetryWithTheSameResult_ReturnsTheSameOutcome_AndRecordsOnce()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));
        var first = await SubmitAsync(match, 3_000);
        _context.Clock.Advance(TimeSpan.FromSeconds(30));

        var retry = await SubmitAsync(match, 3_000);

        retry.Value.ShouldBe(first.Value);
        _context.Rankings.Records.ShouldBe(1);
    }

    [Fact]
    public async Task DifferentResultForAFinishedMatch_IsAConflict()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));
        await SubmitAsync(match, 3_000);

        (await SubmitAsync(match, 4_000)).Error.ShouldBe(MatchErrors.AlreadySubmitted);
    }

    [Fact]
    public async Task LosingAConcurrentSubmission_IsAConflict()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));
        _unitOfWork.FailNextCommitWith = new ConcurrencyConflictException("Another request saved the match first.");

        (await SubmitAsync(match, 3_000)).Error.ShouldBe(MatchErrors.AlreadySubmitted);
        _context.Rankings.Records.ShouldBe(0);
    }

    [Fact]
    public async Task AcceptedButNotYetRecorded_IsRecordedByTheRetry_WithTheOriginalTimestamp()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));
        var acceptedAt = _context.Clock.GetUtcNow();
        var session = _matches.Items.Single();
        session.Submit(3_000, Rules, acceptedAt).IsSuccess.ShouldBeTrue(); // crashed right after accepting
        _context.Clock.Advance(TimeSpan.FromSeconds(10));

        var retry = await SubmitAsync(match, 3_000);

        retry.Value.IsPersonalBest.ShouldBeTrue();
        session.IsRecorded.ShouldBeTrue();
        session.SubmittedAt.ShouldBe(acceptedAt);
    }

    [Fact]
    public async Task WithRedisDown_TheScoreIsRecordedAndTheRankComesFromPostgres()
    {
        var match = await StartAsync();
        _context.Clock.Advance(TimeSpan.FromMinutes(2));
        _context.Rankings.IsDown = true;

        var result = await SubmitAsync(match, 3_000);

        result.Value.Rank.ShouldBe(1);
    }
}

internal sealed class InMemoryMatches : IMatchSessionRepository
{
    public List<MatchSession> Items { get; } = [];

    public Task<MatchSession?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(m => m.Id == id));

    public void Add(MatchSession match) => Items.Add(match);
}
