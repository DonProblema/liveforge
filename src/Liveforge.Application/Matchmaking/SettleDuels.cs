using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Domain.Matchmaking;
using Microsoft.Extensions.Logging;

namespace Liveforge.Application.Matchmaking;

/// <summary>
/// Settles duels whose players both finished or ran out of time: result, scores and both ratings in one transaction.
/// It reads the outcome from the match sessions instead of being called by the score submission, so submitting stays
/// as fast as it was and a crash in between loses nothing: the next round finds the duel again. Several instances may
/// run it at once; optimistic concurrency lets one of them settle each duel.
/// </summary>
public sealed partial class SettleDuelsHandler(
    IDuelRepository duels,
    ILeaderboardRepository leaderboards,
    IPlayerRatingRepository ratings,
    IUnitOfWork unitOfWork,
    DuelViewFactory views,
    IMatchmakingEvents events,
    TimeProvider timeProvider,
    ILogger<SettleDuelsHandler> logger)
{
    private const int BatchSize = 200;

    /// <returns>How many duels this call settled.</returns>
    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var settled = 0;
        foreach (var duelId in await duels.GetSettleableAsync(timeProvider.GetUtcNow(), BatchSize, cancellationToken))
        {
            try
            {
                if (await SettleAsync(duelId, cancellationToken))
                {
                    settled++;
                }
            }
            catch (Exception exception) when (exception is ConcurrencyConflictException or UniqueConstraintViolationException)
            {
                // Another instance settled it, or another duel moved the same player's rating. If anything is left to
                // do, the next round does it.
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One broken duel must not hold back the rest.
                MatchmakingMetrics.Failure("settle");
                LogSettleFailed(logger, exception, duelId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        return settled;
    }

    private async Task<bool> SettleAsync(Guid duelId, CancellationToken cancellationToken)
    {
        if (await duels.GetAsync(duelId, cancellationToken) is not { } duel)
        {
            return false;
        }

        var leaderboard = await leaderboards.GetByIdAsync(duel.LeaderboardId, cancellationToken)
            ?? throw new InvalidOperationException($"Duel {duel.Id} references a missing leaderboard.");
        var now = timeProvider.GetUtcNow();
        if (!duel.TrySettle(leaderboard, await duels.GetMatchesAsync(duel, cancellationToken), now))
        {
            return false;
        }

        if (duel.Players[0].Result != DuelResult.NoContest)
        {
            foreach (var player in duel.Players)
            {
                var rating = await ratings.GetAsync(player.PlayerId, leaderboard.Id, cancellationToken);
                if (rating is null)
                {
                    rating = PlayerRating.Start(player.PlayerId, leaderboard.Id);
                    ratings.Add(rating);
                }

                duel.ApplyTo(rating, now);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        MatchmakingMetrics.DuelSettled(leaderboard.Key.Value, duel);

        foreach (var (playerId, view) in await views.CreateForBothAsync(duel, cancellationToken))
        {
            events.DuelSettled(playerId, view);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not settle duel {DuelId}; will retry")]
    private static partial void LogSettleFailed(ILogger logger, Exception exception, Guid duelId);
}
