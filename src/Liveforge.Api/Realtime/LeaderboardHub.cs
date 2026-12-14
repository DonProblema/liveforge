using Liveforge.Api.Authentication;
using Liveforge.Application.Leaderboards;
using Liveforge.Application.Presence;
using Liveforge.Domain.Leaderboards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Liveforge.Api.Realtime;

/// <summary>
/// Live leaderboards. Every connection is a signed-in player: <c>Overtaken</c> goes to the player it concerns,
/// and <c>TopChanged</c> to the connections watching a leaderboard. Clients call the methods below.
/// A connection here also makes the player online (see <see cref="LobbyHub"/>).
/// </summary>
[Authorize]
public sealed class LeaderboardHub(GetLeaderboardHandler getLeaderboard, PresenceTracker presence) : Hub<ILeaderboardClient>
{
    public const string Path = "/hubs/leaderboards";

    // Not cancellable: every connect is counted exactly once, matching the disconnect that will follow.
    public override Task OnConnectedAsync() => presence.ConnectedAsync(Context.User!.GetPlayerId(), CancellationToken.None);

    public override Task OnDisconnectedAsync(Exception? exception) =>
        presence.DisconnectedAsync(Context.User!.GetPlayerId(), CancellationToken.None);

    /// <summary>How many rows <c>TopChanged</c> carries.</summary>
    public const int TopSize = 10;

    /// <summary>
    /// Starts receiving <c>TopChanged</c> for a leaderboard and returns its current top, so the client needs no
    /// separate request. The connection joins first and reads second: an update in between is sent, never missed.
    /// </summary>
    public async Task<LeaderboardPage> WatchLeaderboard(string key)
    {
        var leaderboardKey = LeaderboardKey.Create(key);
        if (!leaderboardKey.IsSuccess)
        {
            throw new HubException(leaderboardKey.Error.Code);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(leaderboardKey.Value.Value), Context.ConnectionAborted);

        var top = await getLeaderboard.HandleAsync(new GetLeaderboardQuery(leaderboardKey.Value.Value, TopSize), Context.ConnectionAborted);
        if (!top.IsSuccess)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(leaderboardKey.Value.Value), Context.ConnectionAborted);
            throw new HubException(top.Error.Code);
        }

        return top.Value;
    }

    public Task UnwatchLeaderboard(string key)
    {
        var leaderboardKey = LeaderboardKey.Create(key);
        return leaderboardKey.IsSuccess
            ? Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(leaderboardKey.Value.Value), Context.ConnectionAborted)
            : Task.CompletedTask;
    }

    public static string GroupName(string leaderboardKey) => $"leaderboard:{leaderboardKey}";
}
