using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Economy;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Rewards;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Liveforge.Infrastructure.Persistence.Repositories;

internal sealed class RewardRepository(LiveforgeDbContext dbContext) : IRewardRepository
{
    public Task<Reward?> GetAsync(Guid playerId, Guid rewardId, CancellationToken cancellationToken) =>
        dbContext.Rewards.SingleOrDefaultAsync(r => r.Id == rewardId && r.PlayerId == playerId, cancellationToken);

    public Task<Reward?> GetBySourceAsync(Guid playerId, string sourceKey, CancellationToken cancellationToken) =>
        dbContext.Rewards.SingleOrDefaultAsync(r => r.PlayerId == playerId && r.SourceKey == sourceKey, cancellationToken);

    public async Task<IReadOnlyList<Reward>> GetPendingAsync(Guid playerId, int limit, CancellationToken cancellationToken) =>
        await dbContext.Rewards.AsNoTracking()
            .Where(r => r.PlayerId == playerId && r.ClaimedAt == null)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public void Add(Reward reward) => dbContext.Rewards.Add(reward);
}

internal sealed class DailyStreakRepository(LiveforgeDbContext dbContext) : IDailyStreakRepository
{
    public Task<DailyStreak?> GetAsync(Guid playerId, CancellationToken cancellationToken) =>
        dbContext.DailyStreaks.SingleOrDefaultAsync(s => s.PlayerId == playerId, cancellationToken);

    public void Add(DailyStreak streak) => dbContext.DailyStreaks.Add(streak);
}

internal sealed class SeasonPrizeStore(LiveforgeDbContext dbContext) : ISeasonPrizeStore
{
    public async Task<IReadOnlyList<Guid>> GetSeasonsAwaitingPrizesAsync(int limit, CancellationToken cancellationToken) =>
        await dbContext.Seasons.AsNoTracking()
            .Where(s => s.Status == SeasonStatus.Closed
                && EF.Property<DateTimeOffset?>(s, Configurations.SeasonConfiguration.PrizesGrantedAt) == null)
            .OrderBy(s => s.ClosedAt)
            .Select(s => s.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<int?> GrantAsync(
        Guid seasonId, IReadOnlyList<PrizeTier> tiers, Currency currency, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The Npgsql retrying execution strategy requires user transactions to run inside it, as one retriable unit.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Conditional mark first: exactly one caller wins, and its row lock makes a concurrent caller wait and
            // then match nothing. A season that is not closed (final ranks not written) is never granted.
            var marked = await dbContext.Database.ExecuteSqlAsync(
                $"""
                UPDATE liveforge.seasons SET prizes_granted_at = {now}
                WHERE id = {seasonId} AND status = {nameof(SeasonStatus.Closed)} AND prizes_granted_at IS NULL
                """,
                cancellationToken);

            if (marked == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (int?)null;
            }

            // One statement for every winner. ON CONFLICT DO NOTHING is the second guard: even a prize granted by
            // some earlier path is never duplicated.
            // gen_random_uuid: Postgres 17 has no built-in UUIDv7 (it arrives in 18).
            var granted = await dbContext.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO liveforge.rewards (id, player_id, kind, source_key, currency, amount, description, created_at)
                SELECT gen_random_uuid(), e.player_id, @kind, @source_key, @currency, t.amount,
                       left(format('%s, season %s: finished #%s', l.name, s.number, e.final_rank), @max_description),
                       @now
                FROM liveforge.score_entries e
                JOIN liveforge.seasons s ON s.id = e.season_id
                JOIN liveforge.leaderboards l ON l.id = s.leaderboard_id
                JOIN unnest(@from_ranks, @to_ranks, @amounts) AS t(from_rank, to_rank, amount)
                  ON e.final_rank BETWEEN t.from_rank AND t.to_rank
                WHERE e.season_id = @season_id
                ON CONFLICT (player_id, source_key) DO NOTHING
                """,
                [
                    new NpgsqlParameter("kind", nameof(RewardKind.SeasonPrize)),
                    new NpgsqlParameter("source_key", Reward.SeasonSourceKey(seasonId)),
                    new NpgsqlParameter("currency", currency.ToString()),
                    new NpgsqlParameter("max_description", Reward.MaxDescriptionLength),
                    new NpgsqlParameter("now", now),
                    new NpgsqlParameter("from_ranks", tiers.Select(t => t.FromRank).ToArray()),
                    new NpgsqlParameter("to_ranks", tiers.Select(t => t.ToRank).ToArray()),
                    new NpgsqlParameter("amounts", tiers.Select(t => t.Coins).ToArray()),
                    new NpgsqlParameter("season_id", seasonId),
                ],
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return (int?)granted;
        });
    }
}
