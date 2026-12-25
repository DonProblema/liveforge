using System.Buffers.Text;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matches;

namespace Liveforge.Application.Matches;

public sealed record StartMatchCommand(string? LeaderboardKey, Guid PlayerId);

/// <param name="SigningKey">Per-match HMAC key (URL-safe Base64). Only sent here; the client signs the result with it.</param>
/// <param name="MinDurationSeconds">Results submitted sooner than this are rejected.</param>
public sealed record MatchStarted(
    Guid MatchId, string Leaderboard, string SigningKey, DateTimeOffset StartedAt, DateTimeOffset ExpiresAt, int MinDurationSeconds)
{
    public static MatchStarted From(MatchSession match, Leaderboard leaderboard) => new(
        match.Id,
        leaderboard.Key.Value,
        Base64Url.EncodeToString(match.SigningKey),
        match.StartedAt,
        match.ExpiresAt,
        (int)Math.Ceiling(leaderboard.Rules.MinMatchDuration.TotalSeconds));
}

public sealed class StartMatchHandler(
    ILeaderboardRepository leaderboards,
    IMatchSessionRepository matches,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<Result<MatchStarted>> HandleAsync(StartMatchCommand command, CancellationToken cancellationToken)
    {
        var key = LeaderboardKey.Create(command.LeaderboardKey);
        if (!key.IsSuccess)
        {
            return key.Error;
        }

        var leaderboard = await leaderboards.GetByKeyAsync(key.Value, cancellationToken);
        if (leaderboard is null)
        {
            return LeaderboardErrors.NotFound;
        }

        var match = MatchSession.Start(command.PlayerId, leaderboard, MatchSignature.NewKey(), timeProvider.GetUtcNow());
        matches.Add(match);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        MatchMetrics.Started(leaderboard.Key.Value);
        return MatchStarted.From(match, leaderboard);
    }
}
