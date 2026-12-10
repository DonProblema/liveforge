namespace Liveforge.Domain.Leaderboards;

/// <summary>
/// A player's best score in a season: the system of record for rankings. Redis holds a projection of these rows.
/// <see cref="FinalRank"/> is written once, atomically, when the season closes.
/// </summary>
public sealed class ScoreEntry
{
    // Required by EF Core for materialisation; entries are written with a single upsert statement.
    private ScoreEntry() { }

    public Guid SeasonId { get; private set; }

    public Guid PlayerId { get; private set; }

    public long Score { get; private set; }

    public DateTimeOffset AchievedAt { get; private set; }

    public int? FinalRank { get; private set; }
}
