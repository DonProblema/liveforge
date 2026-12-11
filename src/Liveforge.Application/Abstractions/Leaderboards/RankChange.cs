namespace Liveforge.Application.Abstractions.Leaderboards;

/// <summary>What a better score did to the ranking, read in the same atomic step as the write.</summary>
/// <param name="PreviousRank">The player's rank before, or <c>null</c> if they were not on the board yet.</param>
/// <param name="Rank">The player's rank now.</param>
/// <param name="Overtaken">
/// Players the move pushed down one place, nearest first, with their new rank. Capped: a newcomer who goes straight
/// to the top overtakes everyone, but only the few just below are worth telling.
/// </param>
public sealed record RankChange(int? PreviousRank, int Rank, IReadOnlyList<RankedEntry> Overtaken);
