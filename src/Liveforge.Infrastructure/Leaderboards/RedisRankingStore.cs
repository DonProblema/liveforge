using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Liveforge.Infrastructure.Leaderboards;

/// <summary>
/// One Redis sorted set per season: member = player id, score = <see cref="RankingScore"/> (score + tie-breaker).
/// <list type="bullet">
/// <item>Writes use <c>ZADD GT</c>/<c>LT</c>, so a stale or duplicate write can never lower a player's best.</item>
/// <item>A <c>:ready</c> marker records that the set was fully loaded. If Redis lost the data (restart, failover,
/// flush) the marker is gone too, and the next read rebuilds the set from Postgres. The rebuild also uses
/// <c>ZADD GT</c>/<c>LT</c>, so it merges safely with writes that happen while it runs.</item>
/// </list>
/// </summary>
internal sealed partial class RedisRankingStore(
    IConnectionMultiplexer redis,
    LiveforgeDbContext dbContext,
    ILogger<RedisRankingStore> logger) : IRankingStore
{
    private const int RebuildBatchSize = 1_000;
    private static readonly TimeSpan RebuildLockTtl = TimeSpan.FromSeconds(30);

    private IDatabase Db => redis.GetDatabase();

    public Task RecordAsync(Season season, SortOrder sortOrder, Guid playerId, long score, DateTimeOffset achievedAt, CancellationToken cancellationToken) =>
        Guard(() => Db.SortedSetAddAsync(
            RankingKey(season), Member(playerId), RankingScore.Encode(sortOrder, score, achievedAt, season.StartsAt), OnlyIfBetter(sortOrder)));

    public Task<IReadOnlyList<RankedEntry>> GetRangeAsync(Season season, SortOrder sortOrder, int offset, int count, CancellationToken cancellationToken) =>
        Guard<IReadOnlyList<RankedEntry>>(async () =>
        {
            await EnsureLoadedAsync(season, sortOrder, cancellationToken);
            var rows = await Db.SortedSetRangeByRankWithScoresAsync(RankingKey(season), offset, offset + count - 1, ReadOrder(sortOrder));
            return rows.Select((row, index) => new RankedEntry(offset + index + 1, ParseMember(row.Element), RankingScore.Decode(row.Score))).ToList();
        });

    public Task<RankedEntry?> GetEntryAsync(Season season, SortOrder sortOrder, Guid playerId, CancellationToken cancellationToken) =>
        Guard(async () =>
        {
            await EnsureLoadedAsync(season, sortOrder, cancellationToken);
            var key = RankingKey(season);
            var member = Member(playerId);

            var rank = Db.SortedSetRankAsync(key, member, ReadOrder(sortOrder));
            var score = Db.SortedSetScoreAsync(key, member);
            await Task.WhenAll(rank, score);

            return rank.Result is { } zeroBased && score.Result is { } encoded
                ? new RankedEntry((int)zeroBased + 1, playerId, RankingScore.Decode(encoded))
                : null;
        });

    public Task RetireAsync(Season season, TimeSpan retainFor, CancellationToken cancellationToken) =>
        Guard(() => Task.WhenAll(
            Db.KeyExpireAsync(RankingKey(season), retainFor),
            Db.KeyExpireAsync(ReadyKey(season), retainFor)));

    private async Task EnsureLoadedAsync(Season season, SortOrder sortOrder, CancellationToken cancellationToken)
    {
        if (await Db.KeyExistsAsync(ReadyKey(season)))
        {
            return;
        }

        // One instance rebuilds; the others keep serving what is already in the set until it finishes.
        var lockToken = Guid.NewGuid().ToString("N");
        if (!await Db.LockTakeAsync(LockKey(season), lockToken, RebuildLockTtl))
        {
            return;
        }

        try
        {
            var loaded = 0;
            var entries = dbContext.ScoreEntries.AsNoTracking()
                .Where(e => e.SeasonId == season.Id)
                .Select(e => new { e.PlayerId, e.Score, e.AchievedAt })
                .AsAsyncEnumerable();

            var batch = new List<SortedSetEntry>(RebuildBatchSize);
            await foreach (var entry in entries.WithCancellation(cancellationToken))
            {
                batch.Add(new SortedSetEntry(Member(entry.PlayerId), RankingScore.Encode(sortOrder, entry.Score, entry.AchievedAt, season.StartsAt)));
                if (batch.Count == RebuildBatchSize)
                {
                    loaded += await FlushAsync(season, sortOrder, batch);
                }
            }

            loaded += await FlushAsync(season, sortOrder, batch);
            await Db.StringSetAsync(ReadyKey(season), DateTimeOffset.UtcNow.ToString("O"));
            LogRebuilt(logger, season.Id, loaded);
        }
        finally
        {
            await Db.LockReleaseAsync(LockKey(season), lockToken);
        }
    }

    private async Task<int> FlushAsync(Season season, SortOrder sortOrder, List<SortedSetEntry> batch)
    {
        if (batch.Count == 0)
        {
            return 0;
        }

        await Db.SortedSetAddAsync(RankingKey(season), [.. batch], OnlyIfBetter(sortOrder));
        var count = batch.Count;
        batch.Clear();
        return count;
    }

    private static async Task Guard(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            throw new RankingStoreUnavailableException("Redis ranking store unavailable.", exception);
        }
    }

    private static async Task<T> Guard<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            throw new RankingStoreUnavailableException("Redis ranking store unavailable.", exception);
        }
    }

    // Season ids are unique across leaderboards, so they make collision-free keys; the hash tag {…} keeps a
    // season's keys on the same Redis Cluster slot.
    private static RedisKey RankingKey(Season season) => $"lf:rank:{{{season.Id:N}}}";

    private static RedisKey ReadyKey(Season season) => $"lf:rank:{{{season.Id:N}}}:ready";

    private static RedisKey LockKey(Season season) => $"lf:rank:{{{season.Id:N}}}:rebuild";

    private static RedisValue Member(Guid playerId) => playerId.ToString("N");

    private static Guid ParseMember(RedisValue member) => Guid.ParseExact(member.ToString(), "N");

    // The encoded score already accounts for sort order and tie-breaking, so "better" means a higher encoded value
    // for HigherIsBetter boards and a lower one for LowerIsBetter boards.
    private static SortedSetWhen OnlyIfBetter(SortOrder sortOrder) =>
        sortOrder == SortOrder.HigherIsBetter ? SortedSetWhen.GreaterThan : SortedSetWhen.LessThan;

    private static Order ReadOrder(SortOrder sortOrder) =>
        sortOrder == SortOrder.HigherIsBetter ? Order.Descending : Order.Ascending;

    [LoggerMessage(Level = LogLevel.Information, Message = "Rebuilt Redis ranking for season {SeasonId} from Postgres ({Entries} entries)")]
    private static partial void LogRebuilt(ILogger logger, Guid seasonId, int entries);
}
