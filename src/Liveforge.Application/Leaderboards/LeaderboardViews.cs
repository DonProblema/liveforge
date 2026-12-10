using Liveforge.Domain.Leaderboards;

namespace Liveforge.Application.Leaderboards;

public sealed record LeaderboardSummary(string Key, string Name, SortOrder SortOrder, ResetSchedule ResetSchedule, DateTimeOffset CurrentSeasonEndsAt);

public sealed record SeasonView(int Number, DateTimeOffset StartsAt, DateTimeOffset EndsAt, SeasonStatus Status)
{
    public static SeasonView From(Season season) => new(season.Number, season.StartsAt, season.EndsAt, season.Status);
}

public sealed record LeaderboardRow(int Rank, Guid PlayerId, string DisplayName, long Score);

public sealed record LeaderboardPage(string Key, string Name, SortOrder SortOrder, SeasonView Season, IReadOnlyList<LeaderboardRow> Entries);

/// <param name="Player">The requesting player's own row.</param>
/// <param name="Neighbours">Rows around the player, including the player, in rank order.</param>
public sealed record PlayerStanding(string Key, SeasonView Season, LeaderboardRow Player, IReadOnlyList<LeaderboardRow> Neighbours);

public static class LeaderboardQueryLimits
{
    public const int DefaultTop = 10;
    public const int MaxTop = 100;
    public const int DefaultRange = 5;
    public const int MaxRange = 10;
}
