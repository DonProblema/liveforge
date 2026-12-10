using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;

namespace Liveforge.Domain.Matches;

public enum MatchStatus
{
    /// <summary>Started and waiting for its result.</summary>
    Open,
    /// <summary>A plausible result was accepted. It may still be waiting to be written to the leaderboard.</summary>
    Submitted,
    /// <summary>The result broke a plausibility rule. The match cannot be submitted again.</summary>
    Rejected,
}

/// <summary>
/// One match a player started on the server. Scores are only accepted for a match the server knows about, once,
/// within its time limit, and signed with the key the server issued for it. The server measures the match duration
/// itself (start to submission) to judge whether the score is plausible.
/// </summary>
public sealed class MatchSession
{
    private MatchSession(Guid id, Guid playerId, Guid leaderboardId, byte[] signingKey, DateTimeOffset startedAt, DateTimeOffset expiresAt)
    {
        Id = id;
        PlayerId = playerId;
        LeaderboardId = leaderboardId;
        SigningKey = signingKey;
        StartedAt = startedAt;
        ExpiresAt = expiresAt;
        Status = MatchStatus.Open;
    }

    // Required by EF Core for materialisation.
    private MatchSession() => SigningKey = null!;

    public Guid Id { get; private set; }

    public Guid PlayerId { get; private set; }

    public Guid LeaderboardId { get; private set; }

    /// <summary>Per-match HMAC key, sent to the client once when the match starts.</summary>
    public byte[] SigningKey { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public MatchStatus Status { get; private set; }

    public long? Score { get; private set; }

    /// <summary>Server time of the accepted submission; also the time the score counts as achieved.</summary>
    public DateTimeOffset? SubmittedAt { get; private set; }

    /// <summary>Error code of the plausibility rule the result broke, kept for anti-cheat review.</summary>
    public string? RejectionCode { get; private set; }

    public int? SeasonNumber { get; private set; }

    public bool? IsPersonalBest { get; private set; }

    /// <summary>Whether the accepted score has been written to the leaderboard.</summary>
    public bool IsRecorded => SeasonNumber is not null;

    public static MatchSession Start(Guid playerId, Leaderboard leaderboard, byte[] signingKey, DateTimeOffset now) =>
        new(Guid.CreateVersion7(now), playerId, leaderboard.Id, signingKey, now, now + leaderboard.Rules.MaxMatchDuration);

    /// <summary>
    /// The same result sent again, typically a client retrying after a timeout. It gets the original outcome
    /// instead of an error, so retries are safe.
    /// </summary>
    public bool IsRetryOf(long score) => Status == MatchStatus.Submitted && Score == score;

    /// <summary>Accepts the result of an open match if it is in time and plausible; otherwise the match is rejected.</summary>
    public Result Submit(long score, ScoreRules rules, DateTimeOffset now)
    {
        if (Status != MatchStatus.Open)
        {
            return MatchErrors.AlreadySubmitted;
        }

        if (now > ExpiresAt)
        {
            return MatchErrors.Expired;
        }

        Score = score;
        SubmittedAt = now;

        var plausibility = rules.Check(score, now - StartedAt);
        if (!plausibility.IsSuccess)
        {
            Status = MatchStatus.Rejected;
            RejectionCode = plausibility.Error.Code;
            return plausibility.Error;
        }

        Status = MatchStatus.Submitted;
        return Result.Success();
    }

    public void MarkRecorded(int seasonNumber, bool isPersonalBest)
    {
        if (Status != MatchStatus.Submitted)
        {
            throw new InvalidOperationException("Only a submitted match can be recorded.");
        }

        SeasonNumber = seasonNumber;
        IsPersonalBest = isPersonalBest;
    }
}
