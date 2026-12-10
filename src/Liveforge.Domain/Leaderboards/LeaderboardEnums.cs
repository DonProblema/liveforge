namespace Liveforge.Domain.Leaderboards;

public enum SortOrder
{
    /// <summary>Higher scores rank first (points, distance).</summary>
    HigherIsBetter,

    /// <summary>Lower scores rank first (race times in milliseconds).</summary>
    LowerIsBetter,
}

public enum ResetSchedule
{
    /// <summary>Seasons run Monday 00:00 UTC to the next Monday 00:00 UTC.</summary>
    Weekly,

    /// <summary>Seasons run from the first day of a month 00:00 UTC to the first day of the next month.</summary>
    Monthly,
}

public enum SeasonStatus
{
    Active,
    Closed,
}
