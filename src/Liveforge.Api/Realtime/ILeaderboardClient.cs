using Liveforge.Application.Leaderboards;

namespace Liveforge.Api.Realtime;

/// <summary>Messages the server pushes to connected game clients on <c>/hubs/leaderboards</c>.</summary>
public interface ILeaderboardClient
{
    /// <summary>The top of a watched leaderboard changed. Sent at most once per interval per leaderboard.</summary>
    Task TopChanged(LeaderboardPage page);

    /// <summary>Someone beat this player's best and pushed them down. Sent to all of the player's connections.</summary>
    Task Overtaken(OvertakenNotification notification);
}

/// <param name="YourRank">The player's rank now, one place lower than before.</param>
/// <param name="By">The player who moved ahead, with their new rank and score.</param>
public sealed record OvertakenNotification(string Leaderboard, int SeasonNumber, int YourRank, long YourScore, LeaderboardRow By);
