using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Common;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matchmaking;
using Microsoft.Extensions.Options;

namespace Liveforge.Application.Matchmaking;

public sealed record FindOpponentCommand(string? LeaderboardKey, Guid PlayerId);

/// <summary>
/// Joins the queue of a game mode. Joining again (a double tap, a retry after a timeout, a second device) continues
/// the same search, and a player with a duel to start gets that duel: nobody can be in two at once.
/// </summary>
public sealed class FindOpponentHandler(
    IMatchmakingStore queue,
    ILeaderboardRepository leaderboards,
    IDuelRepository duels,
    IPlayerRatingRepository ratings,
    DuelViewFactory views,
    TimeProvider timeProvider,
    IOptions<MatchmakingOptions> options)
{
    public async Task<Result<TicketView>> HandleAsync(FindOpponentCommand command, CancellationToken cancellationToken)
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

        // Postgres first: a pending duel counts even if Redis lost the ticket that pointed to it.
        var now = timeProvider.GetUtcNow();
        if (await duels.GetAwaitingStartAsync(command.PlayerId, now, cancellationToken) is { } pending)
        {
            return new TicketView(TicketStatus.Matched, null, await views.CreateAsync(pending, command.PlayerId, cancellationToken));
        }

        var rating = await ratings.GetAsync(command.PlayerId, leaderboard.Id, cancellationToken);
        var wanted = new QueueTicket(Guid.NewGuid(), command.PlayerId, leaderboard.Id, rating?.Rating ?? Elo.InitialRating, now);

        try
        {
            var ticket = await queue.EnqueueAsync(wanted, options.Value.TicketLease, cancellationToken);
            if (ticket.DuelId is { } duelId && await duels.GetAsync(duelId, cancellationToken) is { } duel)
            {
                if (duel.AwaitsStartBy(command.PlayerId, now))
                {
                    // Paired between the two checks.
                    return new TicketView(TicketStatus.Matched, null, await views.CreateAsync(duel, command.PlayerId, cancellationToken));
                }

                // Left over from a duel they already started (or missed): this is a new search.
                await queue.ForgetDuelAsync(command.PlayerId, duelId, cancellationToken);
                ticket = await queue.EnqueueAsync(wanted, options.Value.TicketLease, cancellationToken);
            }

            return ticket.LeaderboardId == leaderboard.Id
                ? ticket.ToSearching(leaderboard.Key.Value, now, options.Value)
                : MatchmakingErrors.AlreadyQueued;
        }
        catch (MatchmakingStoreUnavailableException)
        {
            return MatchmakingErrors.Unavailable;
        }
    }
}

/// <summary>How the search is going. Asking also keeps it alive.</summary>
public sealed class GetTicketHandler(
    IMatchmakingStore queue,
    ILeaderboardRepository leaderboards,
    IDuelRepository duels,
    DuelViewFactory views,
    TimeProvider timeProvider,
    IOptions<MatchmakingOptions> options)
{
    public async Task<Result<TicketView>> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        QueueTicket? ticket;
        try
        {
            ticket = await queue.RenewAsync(playerId, options.Value.TicketLease, cancellationToken);
        }
        catch (MatchmakingStoreUnavailableException)
        {
            return MatchmakingErrors.Unavailable;
        }

        // One read decides. Asking twice ("is there a duel to start?", then "does it exist?") would tell a player whose
        // duel is saved in between that they are not searching.
        var duel = ticket switch
        {
            null => await duels.GetAwaitingStartAsync(playerId, now, cancellationToken),
            { DuelId: { } duelId } => await duels.GetAsync(duelId, cancellationToken),
            _ => null,
        };

        if (duel is not null && duel.AwaitsStartBy(playerId, now))
        {
            return new TicketView(TicketStatus.Matched, null, await views.CreateAsync(duel, playerId, cancellationToken));
        }

        // A ticket whose duel does not exist is being paired right now: to the player, still searching.
        if (ticket is null || duel is not null)
        {
            return MatchmakingErrors.NotQueued;
        }

        var leaderboard = await leaderboards.GetByIdAsync(ticket.LeaderboardId, cancellationToken)
            ?? throw new InvalidOperationException($"Ticket {ticket.TicketId} references a missing leaderboard.");
        return ticket.ToSearching(leaderboard.Key.Value, now, options.Value);
    }
}

/// <summary>Leaves the queue. Leaving twice is fine; leaving after an opponent was found is too late.</summary>
public sealed class CancelSearchHandler(IMatchmakingStore queue, IDuelRepository duels, TimeProvider timeProvider)
{
    public async Task<Result> HandleAsync(Guid playerId, CancellationToken cancellationToken)
    {
        CancelOutcome outcome;
        try
        {
            outcome = await queue.CancelAsync(playerId, cancellationToken);
        }
        catch (MatchmakingStoreUnavailableException)
        {
            return MatchmakingErrors.Unavailable;
        }

        if (outcome.Removed)
        {
            return Result.Success();
        }

        var isBeingPaired = outcome.DuelId is { } duelId && await duels.GetAsync(duelId, cancellationToken) is null;
        return isBeingPaired || await duels.GetAwaitingStartAsync(playerId, timeProvider.GetUtcNow(), cancellationToken) is not null
            ? MatchmakingErrors.AlreadyMatched
            : Result.Success();
    }
}

internal static class QueueTicketExtensions
{
    public static TicketView ToSearching(this QueueTicket ticket, string leaderboard, DateTimeOffset now, MatchmakingOptions options) =>
        new(TicketStatus.Searching,
            new SearchView(leaderboard, ticket.Rating, options.Window.After(now - ticket.QueuedAt), ticket.QueuedAt, now + options.TicketLease),
            null);
}
