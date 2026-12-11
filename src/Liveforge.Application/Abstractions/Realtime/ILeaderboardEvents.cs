using Liveforge.Application.Abstractions.Leaderboards;

namespace Liveforge.Application.Abstractions.Realtime;

/// <summary>
/// Where use cases report leaderboard moves that players may want to hear about live. Best effort: implementations
/// must return immediately and never throw, so a slow or broken notification path cannot fail or slow down the
/// score submission that triggered it.
/// </summary>
public interface ILeaderboardEvents
{
    void PersonalBestRecorded(PersonalBestRecorded recorded);
}

/// <param name="Change">How the ranking moved; its overtaken players are the ones to notify.</param>
public sealed record PersonalBestRecorded(string LeaderboardKey, int SeasonNumber, Guid PlayerId, long Score, RankChange Change);

/// <summary>For hosts that push nothing live (tools, tests): every event is ignored.</summary>
public sealed class NoLeaderboardEvents : ILeaderboardEvents
{
    public static readonly NoLeaderboardEvents Instance = new();

    public void PersonalBestRecorded(PersonalBestRecorded recorded)
    {
    }
}
