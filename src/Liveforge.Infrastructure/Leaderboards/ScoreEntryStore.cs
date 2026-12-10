using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Liveforge.Infrastructure.Leaderboards;

/// <summary>
/// Score entries in Postgres, written and ranked with plain SQL: the guarantees here (atomic best-score upsert,
/// atomic season close) come from single statements and row locks, not from read-modify-write in C#.
/// </summary>
internal sealed class ScoreEntryStore(LiveforgeDbContext dbContext) : IScoreEntryStore
{
    public async Task<ScoreWrite> SubmitBestAsync(
        Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, CancellationToken cancellationToken)
    {
        // - Inserts the first score, or replaces the stored one only if the new one is strictly better
        //   (ties keep the earlier score), in a single statement: no lost updates between concurrent submissions.
        // - Reads the season row FOR SHARE: while CloseSeasonAsync holds it, the insert waits, and once the season
        //   is closed the insert matches no row. No score can slip into a season after its final ranks are written.
        // - Reports whether the season was active, so "closed" and "not an improvement" are told apart here.
        // Not composed with LINQ operators: EF would wrap it in a subquery, which a data-modifying CTE cannot be.
        var rows = await dbContext.Database.SqlQueryRaw<SubmitBestRow>(
                Statements[sortOrder].SubmitBest,
                new NpgsqlParameter("season_id", season.Id),
                new NpgsqlParameter("player_id", playerId),
                new NpgsqlParameter("score", score),
                new NpgsqlParameter("achieved_at", achievedAt))
            .ToListAsync(cancellationToken);

        var row = rows[0];
        return row.Active == 0 ? ScoreWrite.SeasonClosed
            : row.Written == 1 ? ScoreWrite.Improved
            : ScoreWrite.NotImproved;
    }

    private sealed record SubmitBestRow(int Active, int Written);

    public async Task<IReadOnlyList<RankedEntry>> GetRangeAsync(
        Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken) =>
        await dbContext.Database.SqlQueryRaw<RankedEntry>(
                Statements[sortOrder].GetRange,
                new NpgsqlParameter("season_id", season.Id),
                new NpgsqlParameter("offset", offset),
                new NpgsqlParameter("count", count))
            .ToListAsync(cancellationToken);

    public async Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken)
    {
        // Rank = 1 + number of entries that sort before this one, using the same ordering as GetRangeAsync.
        var rows = await dbContext.Database.SqlQueryRaw<RankedEntry>(
                Statements[sortOrder].GetEntry,
                new NpgsqlParameter("season_id", season.Id),
                new NpgsqlParameter("player_id", playerId))
            .ToListAsync(cancellationToken);

        return rows.SingleOrDefault();
    }

    public Task<bool> CloseSeasonAsync(Season season, SortOrder sortOrder, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The Npgsql retrying execution strategy requires user transactions to run inside it, as one retriable unit.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Conditional status change: exactly one caller (instance) wins, and the row lock it takes blocks
            // concurrent score inserts for this season until the final ranks below are committed.
            var closed = await dbContext.Database.ExecuteSqlAsync(
                $"""
                UPDATE liveforge.seasons SET status = {nameof(SeasonStatus.Closed)}, closed_at = {now}
                WHERE id = {season.Id} AND status = {nameof(SeasonStatus.Active)}
                """,
                cancellationToken);

            if (closed == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            await dbContext.Database.ExecuteSqlRawAsync(
                Statements[sortOrder].WriteFinalRanks,
                [new NpgsqlParameter("season_id", season.Id)],
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    /// <summary>
    /// SQL per sort order. Result columns are snake_case because the naming convention also maps the
    /// <see cref="RankedEntry"/> query type (rank, player_id, score). Built once from fixed fragments. All values are bound as parameters; only the
    /// comparison operator and sort direction differ, and those come from the enum, never from input.
    /// </summary>
    private static readonly Dictionary<SortOrder, RankingStatements> Statements = new()
    {
        [SortOrder.HigherIsBetter] = RankingStatements.Build(better: ">", direction: "DESC"),
        [SortOrder.LowerIsBetter] = RankingStatements.Build(better: "<", direction: "ASC"),
    };

    private sealed record RankingStatements(string SubmitBest, string GetRange, string GetEntry, string WriteFinalRanks)
    {
        public static RankingStatements Build(string better, string direction)
        {
            // Best score first; ties go to whoever got there first; player id makes the order total.
            var order = $"score {direction}, achieved_at ASC, player_id ASC";

            return new RankingStatements(
                SubmitBest: $"""
                    WITH active AS (
                        SELECT s.id FROM liveforge.seasons s
                        WHERE s.id = @season_id AND s.status = 'Active'
                        FOR SHARE OF s),
                    written AS (
                        INSERT INTO liveforge.score_entries AS e (season_id, player_id, score, achieved_at)
                        SELECT id, @player_id, @score, @achieved_at FROM active
                        ON CONFLICT (season_id, player_id) DO UPDATE
                            SET score = EXCLUDED.score, achieved_at = EXCLUDED.achieved_at
                            WHERE EXCLUDED.score {better} e.score
                        RETURNING 1)
                    SELECT (SELECT count(*) FROM active)::int AS active, (SELECT count(*) FROM written)::int AS written
                    """,
                GetRange: $"""
                    SELECT ranked.rank, ranked.player_id, ranked.score
                    FROM (
                        SELECT player_id, score, ROW_NUMBER() OVER (ORDER BY {order})::int AS rank
                        FROM liveforge.score_entries
                        WHERE season_id = @season_id
                    ) AS ranked
                    WHERE ranked.rank > @offset
                    ORDER BY ranked.rank
                    LIMIT @count
                    """,
                // Rank = 1 + number of entries that sort before this one, with the same ordering as GetRange.
                GetEntry: $"""
                    SELECT e.player_id, e.score,
                           (SELECT COUNT(*) FROM liveforge.score_entries o
                            WHERE o.season_id = e.season_id
                              AND (o.score {better} e.score
                                   OR (o.score = e.score AND (o.achieved_at < e.achieved_at
                                       OR (o.achieved_at = e.achieved_at AND o.player_id < e.player_id)))))::int + 1 AS rank
                    FROM liveforge.score_entries e
                    WHERE e.season_id = @season_id AND e.player_id = @player_id
                    """,
                WriteFinalRanks: $"""
                    UPDATE liveforge.score_entries AS e SET final_rank = ranked.rank
                    FROM (
                        SELECT player_id, ROW_NUMBER() OVER (ORDER BY {order}) AS rank
                        FROM liveforge.score_entries
                        WHERE season_id = @season_id
                    ) AS ranked
                    WHERE e.season_id = @season_id AND e.player_id = ranked.player_id
                    """);
        }
    }
}
