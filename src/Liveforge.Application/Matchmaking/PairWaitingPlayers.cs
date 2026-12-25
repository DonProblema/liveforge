using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matchmaking;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Liveforge.Application.Matchmaking;

/// <summary>
/// One round of matchmaking over every mode with players waiting. Deciding who plays whom needs no lock: it works on
/// a snapshot, and each pair is then claimed atomically, which fails if either player cancelled, expired or was
/// paired by another instance meanwhile.
/// </summary>
public sealed partial class PairWaitingPlayersHandler(
    IMatchmakingStore queue,
    ILeaderboardRepository leaderboards,
    IDuelRepository duels,
    IUnitOfWork unitOfWork,
    DuelViewFactory views,
    IMatchmakingEvents events,
    TimeProvider timeProvider,
    IOptions<MatchmakingOptions> options,
    ILogger<PairWaitingPlayersHandler> logger)
{
    /// <summary>Players considered per mode and round, longest wait first, so a huge queue never holds Redis for long.</summary>
    public const int MaxPlayersPerRound = 2_000;

    /// <summary>How long a claim waits for its duel to be saved. If this instance dies in between, players can search again.</summary>
    private static readonly TimeSpan ClaimHold = TimeSpan.FromSeconds(10);

    /// <returns>How many duels were created.</returns>
    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var created = 0;
        foreach (var leaderboardId in await queue.GetModesAsync(cancellationToken))
        {
            var waiting = await queue.GetWaitingAsync(leaderboardId, MaxPlayersPerRound, cancellationToken);
            if (waiting.Count < 2 || await leaderboards.GetByIdAsync(leaderboardId, cancellationToken) is not { } leaderboard)
            {
                continue;
            }

            foreach (var pair in Pairing.Match(waiting, options.Value.Window, timeProvider.GetUtcNow()))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await CreateDuelAsync(leaderboard, pair))
                {
                    created++;
                }
            }
        }

        return created;
    }

    // Not cancellable: a shutdown between the claim and the save would strand both players.
    private async Task<bool> CreateDuelAsync(Leaderboard leaderboard, Pair pair)
    {
        var now = timeProvider.GetUtcNow();
        var duelId = Guid.CreateVersion7(now);
        if (!await queue.TryClaimAsync(leaderboard.Id, pair, duelId, ClaimHold, CancellationToken.None))
        {
            return false;
        }

        var duel = Duel.Create(duelId, leaderboard.Id, pair.First, pair.Second, now, options.Value.StartWithin);
        try
        {
            duels.Add(duel);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            MatchmakingMetrics.Failure("save_duel");
            LogSaveFailed(logger, exception, duelId);
            await queue.ReturnAsync(leaderboard.Id, pair, duelId, options.Value.TicketLease, CancellationToken.None);
            return false;
        }
        finally
        {
            // Nothing else to do with it here, and tracking every duel of a busy round makes each save slower.
            unitOfWork.DiscardChanges();
        }

        MatchmakingMetrics.Paired(leaderboard.Key.Value, pair, now);

        // The duel exists from here on. The ticket and the push only help players find it sooner; Postgres knows.
        try
        {
            await queue.ConfirmAsync(pair, duelId, options.Value.StartWithin, CancellationToken.None);
        }
        catch (MatchmakingStoreUnavailableException exception)
        {
            MatchmakingMetrics.Failure("confirm");
            LogConfirmFailed(logger, exception, duelId);
        }

        foreach (var (playerId, view) in await views.CreateForBothAsync(duel, CancellationToken.None))
        {
            events.MatchFound(playerId, view);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save duel {DuelId}; its players go back to the queue")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception, Guid duelId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not confirm the tickets of duel {DuelId}; players will find it in the database")]
    private static partial void LogConfirmFailed(ILogger logger, Exception exception, Guid duelId);
}
