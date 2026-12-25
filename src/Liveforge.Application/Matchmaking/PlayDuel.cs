using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Matches;
using Liveforge.Domain.Common;
using Liveforge.Domain.Matches;
using Liveforge.Domain.Matchmaking;

namespace Liveforge.Application.Matchmaking;

public sealed record StartDuelCommand(Guid DuelId, Guid PlayerId);

/// <summary>
/// Starts the player's one attempt: a match session like any other, whose result is submitted the usual way.
/// Starting again while it is open returns the same match, so a lost response never costs the duel, and never buys a
/// second attempt.
/// </summary>
public sealed class StartDuelHandler(
    IDuelRepository duels,
    ILeaderboardRepository leaderboards,
    IMatchSessionRepository matches,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<Result<MatchStarted>> HandleAsync(StartDuelCommand command, CancellationToken cancellationToken)
    {
        var started = await TryStartAsync(command, cancellationToken);
        if (started is not null)
        {
            return started;
        }

        // A concurrent request (or the settlement) saved first. Read again and answer from what it left.
        unitOfWork.DiscardChanges();
        return await TryStartAsync(command, cancellationToken) ?? DuelErrors.StartExpired;
    }

    /// <returns>Null if somebody else changed the duel at the same time.</returns>
    private async Task<Result<MatchStarted>?> TryStartAsync(StartDuelCommand command, CancellationToken cancellationToken)
    {
        // Someone else's duel looks the same as a missing one, as with matches.
        var duel = await duels.GetAsync(command.DuelId, cancellationToken);
        if (duel?.Find(command.PlayerId) is not { } player)
        {
            return DuelErrors.NotFound;
        }

        var leaderboard = await leaderboards.GetByIdAsync(duel.LeaderboardId, cancellationToken)
            ?? throw new InvalidOperationException($"Duel {duel.Id} references a missing leaderboard.");
        var now = timeProvider.GetUtcNow();

        if (player.MatchId is { } matchId)
        {
            var existing = await matches.GetAsync(matchId, cancellationToken);
            return existing is { Status: MatchStatus.Open } && now <= existing.ExpiresAt
                ? MatchStarted.From(existing, leaderboard)
                : DuelErrors.AlreadyPlayed;
        }

        var match = MatchSession.Start(command.PlayerId, leaderboard, MatchSignature.NewKey(), now);
        var started = duel.Start(command.PlayerId, match.Id, now);
        if (!started.IsSuccess)
        {
            return started.Error;
        }

        matches.Add(match);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            return null;
        }

        MatchMetrics.Started(leaderboard.Key.Value);
        return MatchStarted.From(match, leaderboard);
    }
}

public sealed class GetDuelHandler(IDuelRepository duels, DuelViewFactory views)
{
    public async Task<Result<DuelView>> HandleAsync(Guid duelId, Guid playerId, CancellationToken cancellationToken)
    {
        var duel = await duels.GetAsync(duelId, cancellationToken);
        return duel?.Find(playerId) is null ? DuelErrors.NotFound : await views.CreateAsync(duel, playerId, cancellationToken);
    }
}

/// <summary>The player's level in each mode where they have finished a duel.</summary>
public sealed class ListRatingsHandler(IPlayerRatingRepository ratings, ILeaderboardRepository leaderboards)
{
    public async Task<IReadOnlyList<RatingView>> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var views = new List<RatingView>();
        foreach (var rating in await ratings.GetAllAsync(playerId, cancellationToken))
        {
            if (await leaderboards.GetByIdAsync(rating.LeaderboardId, cancellationToken) is { } leaderboard)
            {
                views.Add(new RatingView(
                    leaderboard.Key.Value, rating.Rating, rating.IsProvisional, rating.Wins, rating.Losses, rating.Draws));
            }
        }

        return views;
    }
}
