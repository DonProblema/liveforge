namespace Liveforge.Domain.Leaderboards;

/// <summary>One reset period of a leaderboard. Scores are recorded into the season whose window contains them.</summary>
public sealed class Season
{
    private Season(Guid id, Guid leaderboardId, int number, SeasonWindow window, DateTimeOffset now)
    {
        Id = id;
        LeaderboardId = leaderboardId;
        Number = number;
        StartsAt = window.StartsAt;
        EndsAt = window.EndsAt;
        Status = SeasonStatus.Active;
        OpenedAt = now;
    }

    // Required by EF Core for materialisation.
    private Season() { }

    public Guid Id { get; private set; }

    public Guid LeaderboardId { get; private set; }

    /// <summary>1, 2, 3... per leaderboard. For display ("Season 12").</summary>
    public int Number { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public SeasonStatus Status { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public SeasonWindow Window => new(StartsAt, EndsAt);

    public bool IsClosed => Status == SeasonStatus.Closed;

    public static Season Open(Leaderboard leaderboard, int number, SeasonWindow window, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(leaderboard);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);

        return new Season(Guid.CreateVersion7(now), leaderboard.Id, number, window, now);
    }

    /// <summary>A season may only be closed once its window is over.</summary>
    public bool HasEnded(DateTimeOffset now) => now >= EndsAt;
}
