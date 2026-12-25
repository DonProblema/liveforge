using Liveforge.Api.Authentication;
using Liveforge.Application.Matchmaking;
using Liveforge.Application.Presence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Liveforge.Api.Realtime;

/// <summary>Messages the server pushes on <c>/hubs/lobby</c>.</summary>
public interface ILobbyClient
{
    /// <summary>How many players are online now. Sent at most once per broadcast interval, cluster wide, and only on change.</summary>
    Task OnlineCountChanged(long onlineCount);

    /// <summary>The player's search found an opponent: start the duel before its <c>StartBy</c>.</summary>
    Task MatchFound(DuelView duel);

    /// <summary>A duel of the player is over: result, both scores and rating changes.</summary>
    Task DuelSettled(DuelView duel);
}

/// <summary>
/// The lobby: being connected here (or to any other hub) makes a player online. Connections here also receive the
/// online count as it changes, and can ask who is around.
/// </summary>
[Authorize]
public sealed class LobbyHub(PresenceTracker presence, GetLobbyHandler getLobby) : Hub<ILobbyClient>
{
    public const string Path = "/hubs/lobby";
    public const string LobbyGroup = "lobby";

    public override async Task OnConnectedAsync()
    {
        // Not cancellable, and first: every connect is counted exactly once, matching the disconnect that will follow.
        await presence.ConnectedAsync(Context.User!.GetPlayerId(), CancellationToken.None);
        await Groups.AddToGroupAsync(Context.ConnectionId, LobbyGroup, Context.ConnectionAborted);
    }

    public override Task OnDisconnectedAsync(Exception? exception) =>
        presence.DisconnectedAsync(Context.User!.GetPlayerId(), CancellationToken.None);

    /// <summary>The online count and a sample of who is online, most recently active first.</summary>
    public async Task<LobbyView> GetLobby(int size = GetLobbyHandler.DefaultSize)
    {
        var lobby = await getLobby.HandleAsync(size, Context.ConnectionAborted);
        return lobby.IsSuccess ? lobby.Value : throw new HubException(lobby.Error.Code);
    }
}
