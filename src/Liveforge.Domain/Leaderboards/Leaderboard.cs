using Liveforge.Domain.Common;

namespace Liveforge.Domain.Leaderboards;

/// <summary>A ranking for one game mode. Scores live in its <see cref="Season"/>s, which reset on a schedule.</summary>
public sealed class Leaderboard
{
    public const int MaxNameLength = 64;

    private Leaderboard(
        Guid id, LeaderboardKey key, string name, SortOrder sortOrder, ResetSchedule resetSchedule, ScoreRules rules, DateTimeOffset createdAt)
    {
        Id = id;
        Key = key;
        Name = name;
        SortOrder = sortOrder;
        ResetSchedule = resetSchedule;
        Rules = rules;
        CreatedAt = createdAt;
    }

    // Required by EF Core for materialisation.
    private Leaderboard()
    {
        Key = null!;
        Name = null!;
        Rules = null!;
    }

    public Guid Id { get; private set; }

    public LeaderboardKey Key { get; private set; }

    public string Name { get; private set; }

    public SortOrder SortOrder { get; private set; }

    public ResetSchedule ResetSchedule { get; private set; }

    public ScoreRules Rules { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<Leaderboard> Create(
        LeaderboardKey key, string? name, SortOrder sortOrder, ResetSchedule resetSchedule, DateTimeOffset now, ScoreRules? rules = null)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            return LeaderboardErrors.InvalidName;
        }

        return new Leaderboard(Guid.CreateVersion7(now), key, trimmed, sortOrder, resetSchedule, rules ?? ScoreRules.Default, now);
    }

    public SeasonWindow SeasonWindowAt(DateTimeOffset instant) => SeasonCalendar.WindowFor(ResetSchedule, instant);

    /// <summary>Whether <paramref name="candidate"/> beats <paramref name="current"/>. Ties do not: the earlier score keeps its place.</summary>
    public bool IsImprovement(long candidate, long current) =>
        SortOrder == SortOrder.HigherIsBetter ? candidate > current : candidate < current;
}
