using Liveforge.Domain.Economy;
using Liveforge.Domain.Rewards;

namespace Liveforge.Application.Abstractions.Persistence;

public interface IRewardRepository
{
    /// <summary>Tracked for update; null if it does not exist or belongs to another player.</summary>
    Task<Reward?> GetAsync(Guid playerId, Guid rewardId, CancellationToken cancellationToken);

    /// <summary>Tracked for update; null if the player has no reward for <paramref name="sourceKey"/>.</summary>
    Task<Reward?> GetBySourceAsync(Guid playerId, string sourceKey, CancellationToken cancellationToken);

    /// <summary>Unclaimed rewards, oldest first.</summary>
    Task<IReadOnlyList<Reward>> GetPendingAsync(Guid playerId, int limit, CancellationToken cancellationToken);

    void Add(Reward reward);
}

public interface IDailyStreakRepository
{
    /// <summary>Tracked for update; null if the player never claimed a daily reward.</summary>
    Task<DailyStreak?> GetAsync(Guid playerId, CancellationToken cancellationToken);

    void Add(DailyStreak streak);
}

/// <summary>
/// Grants end-of-season prizes from the final ranks frozen when the season closed. Set-based, in the database:
/// a season with thousands of winners is one statement, not thousands of round trips.
/// </summary>
public interface ISeasonPrizeStore
{
    /// <summary>Closed seasons whose prizes were not granted yet, oldest first.</summary>
    Task<IReadOnlyList<Guid>> GetSeasonsAwaitingPrizesAsync(int limit, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: puts a prize in the inbox of every player whose final rank falls in a tier, and marks the
    /// season as granted. Only one caller wins (the mark is conditional) and (player, source) is unique, so reruns
    /// and concurrent instances never grant a prize twice.
    /// </summary>
    /// <returns>The number of prizes granted, or null if the season was already granted (or is not closed).</returns>
    Task<int?> GrantAsync(Guid seasonId, IReadOnlyList<PrizeTier> tiers, Currency currency, DateTimeOffset now, CancellationToken cancellationToken);
}
