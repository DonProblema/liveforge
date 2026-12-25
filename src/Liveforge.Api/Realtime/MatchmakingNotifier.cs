using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Application.Matchmaking;
using Microsoft.AspNetCore.SignalR;

namespace Liveforge.Api.Realtime;

/// <summary>Pushes duel news to a player's lobby connections, on whichever instance they are (Redis backplane).</summary>
internal sealed partial class MatchmakingNotifier(IHubContext<LobbyHub, ILobbyClient> lobby, ILogger<MatchmakingNotifier> logger)
    : IMatchmakingEvents
{
    public void MatchFound(Guid playerId, DuelView duel) =>
        _ = SendAsync("match_found", playerId, client => client.MatchFound(duel));

    public void DuelSettled(Guid playerId, DuelView duel) =>
        _ = SendAsync("duel_settled", playerId, client => client.DuelSettled(duel));

    // Not awaited by the caller, so a slow or broken backplane never holds back the next pair.
    private async Task SendAsync(string type, Guid playerId, Func<ILobbyClient, Task> send)
    {
        try
        {
            await send(lobby.Clients.User(playerId.ToString()));
            RealtimeMetrics.MessageSent(type);
        }
        catch (Exception exception)
        {
            RealtimeMetrics.Failure(type);
            LogSendFailed(logger, exception, type);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not send {Type}; the player finds out by polling")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string type);
}
