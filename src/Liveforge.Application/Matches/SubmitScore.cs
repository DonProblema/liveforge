using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Matches;

/// <param name="Signature">HMAC of the result with the match's signing key; see <see cref="MatchSignature"/>.</param>
public sealed record SubmitScoreCommand(Guid MatchId, Guid PlayerId, long Score, string? Signature);

/// <param name="Rank">
/// The player's rank in the season when the response was built, or null if it could not be read. A retry returns the
/// same outcome but reads the rank again, so it may differ if other players moved in between.
/// </param>
/// <param name="BestScore">The player's best score this season (this one, if it is a personal best).</param>
public sealed record ScoreSubmitted(
    Guid MatchId, string Leaderboard, long Score, int SeasonNumber, bool IsPersonalBest, int? Rank, long? BestScore);

/// <summary>
/// Validates a match result and records it on the leaderboard.
/// <list type="number">
/// <item>The match must belong to the player and the signature must match (a bad signature does not use up the match).</item>
/// <item>The match accepts one result, in time and within the mode's plausibility rules. Accepting it is saved with
/// optimistic concurrency, so of two concurrent submissions for one match only one wins.</item>
/// <item>The accepted score is recorded. If that fails after the match was accepted, the client's retry with the same
/// result records it then: the best-score upsert is idempotent and the score keeps its original timestamp.</item>
/// </list>
/// </summary>
public sealed partial class SubmitScoreHandler(
    IMatchSessionRepository matches,
    ILeaderboardRepository leaderboards,
    ISeasonRepository seasons,
    RecordScoreHandler recordScore,
    RankingReader rankings,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<SubmitScoreHandler> logger)
{
    public async Task<Result<ScoreSubmitted>> HandleAsync(SubmitScoreCommand command, CancellationToken cancellationToken)
    {
        var match = await matches.GetAsync(command.MatchId, cancellationToken);
        if (match is null || match.PlayerId != command.PlayerId)
        {
            // Someone else's match looks the same as a missing one: match ids reveal nothing.
            return MatchErrors.NotFound;
        }

        var leaderboard = await leaderboards.GetByIdAsync(match.LeaderboardId, cancellationToken)
            ?? throw new InvalidOperationException($"Match {match.Id} references a missing leaderboard.");

        if (!MatchSignature.IsValid(match.SigningKey, match.Id, command.Score, command.Signature))
        {
            return Reject(leaderboard, MatchErrors.InvalidSignature);
        }

        if (!match.IsRetryOf(command.Score))
        {
            var accepted = await AcceptAsync(leaderboard, match, command.Score, cancellationToken);
            if (!accepted.IsSuccess)
            {
                return accepted.Error;
            }
        }

        if (!match.IsRecorded)
        {
            var recorded = await RecordAsync(leaderboard, match, cancellationToken);
            if (!recorded.IsSuccess)
            {
                return recorded.Error;
            }
        }

        var standing = await GetStandingAsync(leaderboard, match, cancellationToken);
        return new ScoreSubmitted(
            match.Id,
            leaderboard.Key.Value,
            match.Score!.Value,
            match.SeasonNumber!.Value,
            match.IsPersonalBest!.Value,
            standing?.Rank,
            standing?.Score);
    }

    private async Task<Result> AcceptAsync(Leaderboard leaderboard, MatchSession match, long score, CancellationToken cancellationToken)
    {
        var wasOpen = match.Status == MatchStatus.Open;
        var submitted = match.Submit(score, leaderboard.Rules, timeProvider.GetUtcNow());

        if (!submitted.IsSuccess && !(wasOpen && match.Status == MatchStatus.Rejected))
        {
            // Expired or already finished: nothing changed.
            return Reject(leaderboard, submitted.Error);
        }

        try
        {
            // Saves the acceptance or the rejection. If another submission for this match was saved first, ours
            // matches no row and fails here: one result per match, even under concurrent requests.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            return Reject(leaderboard, MatchErrors.AlreadySubmitted);
        }

        if (!submitted.IsSuccess)
        {
            LogImplausible(logger, match.Id, match.PlayerId, leaderboard.Key.Value, score, submitted.Error.Code);
            return Reject(leaderboard, submitted.Error);
        }

        return Result.Success();
    }

    private async Task<Result> RecordAsync(Leaderboard leaderboard, MatchSession match, CancellationToken cancellationToken)
    {
        var recorded = await recordScore.HandleAsync(
            new RecordScoreCommand(leaderboard.Key.Value, match.PlayerId, match.Score!.Value, match.SubmittedAt!.Value),
            cancellationToken);

        if (!recorded.IsSuccess)
        {
            // In practice: the season closed between acceptance and a late retry.
            return recorded.Error;
        }

        match.MarkRecorded(recorded.Value.SeasonNumber, recorded.Value.IsPersonalBest);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A concurrent retry recorded it too. The score write is idempotent, so the outcome is the same.
        }

        return Result.Success();
    }

    private async Task<RankedEntry?> GetStandingAsync(
        Leaderboard leaderboard, MatchSession match, CancellationToken cancellationToken)
    {
        var season = await seasons.GetByNumberAsync(leaderboard.Id, match.SeasonNumber!.Value, cancellationToken);
        return season is null
            ? null
            : await rankings.GetEntryAsync(season, leaderboard.SortOrder, match.PlayerId, cancellationToken);
    }

    private static Error Reject(Leaderboard leaderboard, Error error)
    {
        MatchMetrics.Rejected(leaderboard.Key.Value, error.Code);
        return error;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Rejected match {MatchId} of player {PlayerId} on {Leaderboard}: score {Score} broke {Rule}")]
    private static partial void LogImplausible(ILogger logger, Guid matchId, Guid playerId, string leaderboard, long score, string rule);
}
