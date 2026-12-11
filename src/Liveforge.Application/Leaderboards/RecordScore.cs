using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Leaderboards;

/// <param name="AchievedAt">Server time at which the score was accepted. It decides the season and breaks ties.</param>
public sealed record RecordScoreCommand(string? LeaderboardKey, Guid PlayerId, long Score, DateTimeOffset AchievedAt);

public sealed record RecordedScore(int SeasonNumber, bool IsPersonalBest);

/// <summary>
/// Writes a score to Postgres first (the system of record), then to the Redis projection. If Redis fails, the
/// score is still recorded and the ranking heals on the next rebuild. A new best that moved the ranking is reported
/// to <see cref="ILeaderboardEvents"/> for live notifications. This handler trusts its input: validating
/// that the score is plausible is the job of score submission, which calls it.
/// </summary>
public sealed partial class RecordScoreHandler(
    ILeaderboardRepository leaderboards,
    ISeasonRepository seasons,
    IScoreEntryStore entries,
    IRankingStore rankings,
    ILeaderboardEvents events,
    TimeProvider timeProvider,
    ILogger<RecordScoreHandler> logger)
{
    /// <summary>How many of the players a new best passes get an "overtaken" notification: the nearest ones.</summary>
    public const int MaxOvertakenNotified = 3;

    public async Task<Result<RecordedScore>> HandleAsync(RecordScoreCommand command, CancellationToken cancellationToken)
    {
        var key = LeaderboardKey.Create(command.LeaderboardKey);
        if (!key.IsSuccess)
        {
            return key.Error;
        }

        if (!RankingScore.IsValid(command.Score))
        {
            return LeaderboardErrors.InvalidScore;
        }

        var leaderboard = await leaderboards.GetByKeyAsync(key.Value, cancellationToken);
        if (leaderboard is null)
        {
            return LeaderboardErrors.NotFound;
        }

        var now = timeProvider.GetUtcNow();
        var window = leaderboard.SeasonWindowAt(command.AchievedAt);
        if (now >= window.EndsAt)
        {
            // Never open a season that is already over: its results may have been paid out.
            return LeaderboardErrors.SeasonClosed;
        }

        var season = await seasons.GetOrOpenAsync(leaderboard, window, now, cancellationToken);
        if (season.IsClosed)
        {
            return LeaderboardErrors.SeasonClosed;
        }

        var written = await entries.SubmitBestAsync(
            season, leaderboard.SortOrder, command.PlayerId, command.Score, command.AchievedAt, cancellationToken);
        if (written == ScoreWrite.SeasonClosed)
        {
            // Closed after our read of the season: the database is the authority.
            return LeaderboardErrors.SeasonClosed;
        }

        var isPersonalBest = written == ScoreWrite.Improved;
        if (isPersonalBest)
        {
            await ProjectToRankingStoreAsync(leaderboard, season, command, cancellationToken);
        }

        LeaderboardMetrics.ScoreRecorded(leaderboard.Key.Value, isPersonalBest);
        return new RecordedScore(season.Number, isPersonalBest);
    }

    private async Task ProjectToRankingStoreAsync(Leaderboard leaderboard, Season season, RecordScoreCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var change = await rankings.RecordAsync(
                season, leaderboard.SortOrder, command.PlayerId, command.Score, command.AchievedAt, MaxOvertakenNotified, cancellationToken);
            if (change is not null)
            {
                events.PersonalBestRecorded(
                    new PersonalBestRecorded(leaderboard.Key.Value, season.Number, command.PlayerId, command.Score, change));
            }
        }
        catch (RankingStoreUnavailableException exception)
        {
            // Postgres already has the score; the Redis projection is rebuilt from it.
            LeaderboardMetrics.RankingStoreFailed("record");
            LogProjectionFailed(logger, exception, leaderboard.Key.Value, command.PlayerId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Score for player {PlayerId} on {Leaderboard} saved to Postgres but not to the ranking store")]
    private static partial void LogProjectionFailed(ILogger logger, Exception exception, string leaderboard, Guid playerId);
}
