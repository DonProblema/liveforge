using Liveforge.Domain.Leaderboards;

namespace Liveforge.UnitTests.Domain;

public sealed class SeasonCalendarTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour = 0, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2026, 12, 7, 0)]   // Monday 00:00, the boundary itself
    [InlineData(2026, 12, 10, 15)] // Thursday
    [InlineData(2026, 12, 13, 23)] // Sunday 23:00
    public void Weekly_WindowRunsFromMondayToMonday(int year, int month, int day, int hour)
    {
        var window = SeasonCalendar.WindowFor(ResetSchedule.Weekly, Utc(year, month, day, hour));

        window.StartsAt.ShouldBe(Utc(2026, 12, 7));
        window.EndsAt.ShouldBe(Utc(2026, 12, 14));
    }

    [Fact]
    public void Weekly_UsesUtcRegardlessOfTheInputOffset()
    {
        // Monday 01:00 in UTC+3 is still Sunday 22:00 UTC: previous week.
        var instant = new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.FromHours(3));

        SeasonCalendar.WindowFor(ResetSchedule.Weekly, instant).StartsAt.ShouldBe(Utc(2026, 12, 7));
    }

    [Fact]
    public void Weekly_CrossesYearBoundaries()
    {
        var window = SeasonCalendar.WindowFor(ResetSchedule.Weekly, Utc(2027, 1, 1));

        window.StartsAt.ShouldBe(Utc(2026, 12, 28));
        window.EndsAt.ShouldBe(Utc(2027, 1, 4));
    }

    [Theory]
    [InlineData(2026, 12, 1, 2026, 12, 2027, 1)]
    [InlineData(2026, 12, 31, 2026, 12, 2027, 1)]
    [InlineData(2027, 2, 15, 2027, 2, 2027, 3)]
    public void Monthly_WindowRunsFromFirstToFirst(int year, int month, int day, int startYear, int startMonth, int endYear, int endMonth)
    {
        var window = SeasonCalendar.WindowFor(ResetSchedule.Monthly, Utc(year, month, day, 12));

        window.StartsAt.ShouldBe(Utc(startYear, startMonth, 1));
        window.EndsAt.ShouldBe(Utc(endYear, endMonth, 1));
    }

    [Fact]
    public void Window_IsHalfOpen()
    {
        var window = SeasonCalendar.WindowFor(ResetSchedule.Weekly, Utc(2026, 12, 10));

        window.Contains(window.StartsAt).ShouldBeTrue();
        window.Contains(window.EndsAt).ShouldBeFalse();
    }
}
