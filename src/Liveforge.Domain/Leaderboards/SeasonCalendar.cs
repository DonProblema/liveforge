namespace Liveforge.Domain.Leaderboards;

/// <summary>A half-open time window [<see cref="StartsAt"/>, <see cref="EndsAt"/>).</summary>
public readonly record struct SeasonWindow(DateTimeOffset StartsAt, DateTimeOffset EndsAt)
{
    public bool Contains(DateTimeOffset instant) => instant >= StartsAt && instant < EndsAt;
}

/// <summary>
/// Season boundaries are a pure function of the schedule and the instant, always in UTC, so every API instance
/// agrees on which season a score belongs to without coordinating.
/// </summary>
public static class SeasonCalendar
{
    public static SeasonWindow WindowFor(ResetSchedule schedule, DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();

        switch (schedule)
        {
            case ResetSchedule.Weekly:
                var daysSinceMonday = ((int)utc.DayOfWeek + 6) % 7;
                var monday = new DateTimeOffset(utc.Date, TimeSpan.Zero).AddDays(-daysSinceMonday);
                return new SeasonWindow(monday, monday.AddDays(7));

            case ResetSchedule.Monthly:
                var firstOfMonth = new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero);
                return new SeasonWindow(firstOfMonth, firstOfMonth.AddMonths(1));

            default:
                throw new ArgumentOutOfRangeException(nameof(schedule), schedule, "Unknown reset schedule.");
        }
    }
}
