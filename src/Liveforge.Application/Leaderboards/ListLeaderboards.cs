using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Leaderboards;

public sealed class ListLeaderboardsHandler(ILeaderboardRepository leaderboards, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<LeaderboardSummary>> HandleAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var all = await leaderboards.GetAllAsync(cancellationToken);
        return all.Select(leaderboard => Summarise(leaderboard, now)).ToList();
    }

    internal static LeaderboardSummary Summarise(Leaderboard leaderboard, DateTimeOffset now) =>
        new(leaderboard.Key.Value, leaderboard.Name, leaderboard.SortOrder, leaderboard.ResetSchedule,
            leaderboard.SeasonWindowAt(now).EndsAt);
}
