using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Presence;
using Liveforge.Domain.Common;

namespace Liveforge.Application.Presence;

public sealed record OnlinePlayer(Guid PlayerId, string DisplayName);

/// <param name="Players">A sample of who is online, most recently active first; not the full list.</param>
public sealed record LobbyView(long OnlineCount, IReadOnlyList<OnlinePlayer> Players);

public sealed record PlayerPresence(Guid PlayerId, bool IsOnline);

public static class PresenceErrors
{
    public static readonly Error TooManyPlayers = Error.Validation(
        "presence.too_many_players", $"Ask for at most {GetPresenceHandler.MaxPlayers} players at a time.");

    public static readonly Error Unavailable = Error.Unavailable(
        "presence.unavailable", "Presence is temporarily unavailable. Try again shortly.");
}

public sealed class GetLobbyHandler(IPresenceStore presence, IPlayerRepository players, TimeProvider timeProvider)
{
    public const int DefaultSize = 20;
    public const int MaxSize = 100;

    public async Task<Result<LobbyView>> HandleAsync(int size, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        try
        {
            var count = await presence.CountOnlineAsync(now, cancellationToken);
            var online = await presence.GetOnlineAsync(now, Math.Clamp(size, 1, MaxSize), cancellationToken);
            var names = await players.GetDisplayNamesAsync(online, cancellationToken);

            // A player deleted since they connected has no name: leave them out rather than show a blank.
            return new LobbyView(
                count,
                online.Where(names.ContainsKey).Select(id => new OnlinePlayer(id, names[id])).ToList());
        }
        catch (PresenceStoreUnavailableException)
        {
            return PresenceErrors.Unavailable;
        }
    }
}

/// <summary>Online status for a set of players: friends lists, a leaderboard page, a party.</summary>
public sealed class GetPresenceHandler(IPresenceStore presence, TimeProvider timeProvider)
{
    public const int MaxPlayers = 100;

    public async Task<Result<IReadOnlyList<PlayerPresence>>> HandleAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken cancellationToken)
    {
        var distinct = playerIds.Distinct().ToList();
        if (distinct.Count > MaxPlayers)
        {
            return PresenceErrors.TooManyPlayers;
        }

        try
        {
            var online = distinct.Count == 0
                ? new HashSet<Guid>()
                : await presence.FilterOnlineAsync(distinct, timeProvider.GetUtcNow(), cancellationToken);
            return distinct.Select(id => new PlayerPresence(id, online.Contains(id))).ToList();
        }
        catch (PresenceStoreUnavailableException)
        {
            return PresenceErrors.Unavailable;
        }
    }
}
