namespace Liveforge.Application.Abstractions.Leaderboards;

/// <param name="Rank">1-based position in the season.</param>
public sealed record RankedEntry(int Rank, Guid PlayerId, long Score);
