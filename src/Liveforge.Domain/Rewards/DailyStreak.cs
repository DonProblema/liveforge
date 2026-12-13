using Liveforge.Domain.Common;

namespace Liveforge.Domain.Rewards;

/// <summary>
/// Consecutive days on which a player claimed the daily reward. Days are UTC calendar days: claiming on two
/// consecutive UTC dates continues the streak; missing a date restarts it at day 1.
/// </summary>
public sealed class DailyStreak
{
    private DailyStreak(Guid playerId) => PlayerId = playerId;

    // Required by EF Core for materialisation.
    private DailyStreak()
    {
    }

    public Guid PlayerId { get; private set; }

    /// <summary>The day of the streak of the last claim (1 = first day).</summary>
    public int Current { get; private set; }

    public int Longest { get; private set; }

    public DateOnly? LastClaimedOn { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public static DailyStreak Start(Guid playerId) => new(playerId);

    public bool HasClaimedOn(DateOnly day) => LastClaimedOn == day;

    /// <summary>The streak day a claim on <paramref name="day"/> would be.</summary>
    public int DayIfClaimedOn(DateOnly day) =>
        LastClaimedOn == day ? Current
        : LastClaimedOn == day.AddDays(-1) ? Current + 1
        : 1;

    /// <returns>The streak day this claim counts as.</returns>
    public Result<int> Claim(DateOnly day, DateTimeOffset now)
    {
        if (LastClaimedOn is { } last && day <= last)
        {
            // Same day, or a clock that went backwards: never pay twice for one day.
            return RewardErrors.AlreadyClaimedToday;
        }

        Current = DayIfClaimedOn(day);
        Longest = Math.Max(Longest, Current);
        LastClaimedOn = day;
        UpdatedAt = now;
        return Current;
    }
}
