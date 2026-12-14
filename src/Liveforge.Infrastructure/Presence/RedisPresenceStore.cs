using Liveforge.Application.Abstractions.Presence;
using StackExchange.Redis;

namespace Liveforge.Infrastructure.Presence;

/// <summary>
/// Presence in Redis, in two structures kept in step by Lua scripts (each script is atomic):
/// <list type="bullet">
/// <item><c>online</c>: a sorted set, member = player id, score = when their presence expires (Unix ms). Counting,
/// listing and "is X online" are single commands on it.</item>
/// <item><c>p:{player}</c>: a hash per online player, field = instance id, value = that instance's expiry. A player
/// connected to two instances stays online when one of them lets go; only the last one takes them offline.</item>
/// </list>
/// Every key shares the <c>{presence}</c> hash tag, so the scripts also run on Redis Cluster (in one slot; presence
/// for millions of players would shard by player instead).
/// </summary>
internal sealed class RedisPresenceStore(IConnectionMultiplexer redis) : IPresenceStore
{
    private const string Prefix = "lf:{presence}:";
    private static readonly RedisKey Online = Prefix + "online";
    private static readonly RedisKey Version = Prefix + "version";
    private static readonly RedisKey Broadcast = Prefix + "broadcast";
    private static readonly RedisKey SweepLock = Prefix + "sweep-lock";

    /// <summary>Players per script call, so a big heartbeat never holds Redis for long.</summary>
    private const int TouchBatchSize = 500;

    /// <summary>
    /// For each player: record this instance's expiry, extend the player's expiry to the latest of their instances,
    /// and report the players that were offline (absent or expired). Any such change bumps the version.
    /// ARGV: prefix, instance, now, expiresAt, player ids...
    /// </summary>
    private const string TouchScript = """
        local online, version = KEYS[1], KEYS[2]
        local prefix, instance, now, expiresAt = ARGV[1], ARGV[2], tonumber(ARGV[3]), tonumber(ARGV[4])
        local cameOnline = {}
        for i = 5, #ARGV do
          local player = ARGV[i]
          local key = prefix .. 'p:' .. player
          local previous = tonumber(redis.call('ZSCORE', online, player))
          if previous == nil or previous <= now then cameOnline[#cameOnline + 1] = player end
          redis.call('HSET', key, instance, expiresAt)
          local latest = expiresAt
          local values = redis.call('HVALS', key)
          for _, value in ipairs(values) do
            local v = tonumber(value)
            if v > latest then latest = v end
          end
          redis.call('PEXPIREAT', key, latest)
          redis.call('ZADD', online, latest, player)
        end
        if #cameOnline > 0 then redis.call('INCR', version) end
        return cameOnline
        """;

    /// <summary>
    /// Drop this instance from the player. If no other instance holds them (unexpired), they go offline now;
    /// otherwise their expiry becomes the latest remaining one. Returns 1 if they went offline.
    /// ARGV: prefix, instance, now, player.
    /// </summary>
    private const string LeaveScript = """
        local online, version = KEYS[1], KEYS[2]
        local prefix, instance, now, player = ARGV[1], ARGV[2], tonumber(ARGV[3]), ARGV[4]
        local key = prefix .. 'p:' .. player
        redis.call('HDEL', key, instance)
        local latest = 0
        local values = redis.call('HVALS', key)
        for _, value in ipairs(values) do
          local v = tonumber(value)
          if v > latest then latest = v end
        end
        if latest > now then
          redis.call('PEXPIREAT', key, latest)
          redis.call('ZADD', online, latest, player)
          return 0
        end
        redis.call('DEL', key)
        if redis.call('ZREM', online, player) == 1 then
          redis.call('INCR', version)
          return 1
        end
        return 0
        """;

    /// <summary>
    /// Only the caller that takes the lock (one per interval) does anything: remove expired players, then report the
    /// online count if the version moved since the last report. Returns the count, -1 (nothing changed) or -2 (not
    /// this caller's turn). ARGV: prefix, now, lock ms.
    /// </summary>
    private const string SweepScript = """
        local online, version, broadcast, lock = KEYS[1], KEYS[2], KEYS[3], KEYS[4]
        local prefix, now, lockMs = ARGV[1], tonumber(ARGV[2]), tonumber(ARGV[3])
        if not redis.call('SET', lock, '1', 'NX', 'PX', lockMs) then return -2 end
        local expired = redis.call('ZRANGEBYSCORE', online, '-inf', now, 'LIMIT', 0, 1000)
        for _, player in ipairs(expired) do
          redis.call('ZREM', online, player)
          redis.call('DEL', prefix .. 'p:' .. player)
        end
        if #expired > 0 then redis.call('INCR', version) end
        local current = redis.call('GET', version) or '0'
        if redis.call('GET', broadcast) == current then return -1 end
        redis.call('SET', broadcast, current)
        return redis.call('ZCOUNT', online, '(' .. now, '+inf')
        """;

    private IDatabase Db => redis.GetDatabase();

    public Task<IReadOnlyList<Guid>> TouchAsync(
        string instanceId, IReadOnlyCollection<Guid> playerIds, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        Guard<IReadOnlyList<Guid>>(async () =>
        {
            var cameOnline = new List<Guid>();
            foreach (var batch in playerIds.Chunk(TouchBatchSize))
            {
                RedisValue[] args = [Prefix, instanceId, now.ToUnixTimeMilliseconds(), expiresAt.ToUnixTimeMilliseconds(), .. batch.Select(Member)];
                var result = (RedisResult[])(await Db.ScriptEvaluateAsync(TouchScript, [Online, Version], args))!;
                cameOnline.AddRange(result.Select(r => Guid.Parse((string)r!)));
            }

            return cameOnline;
        });

    public Task<bool> LeaveAsync(string instanceId, Guid playerId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Guard(async () =>
        {
            var result = await Db.ScriptEvaluateAsync(
                LeaveScript, [Online, Version], [Prefix, instanceId, now.ToUnixTimeMilliseconds(), Member(playerId)]);
            return (int)result == 1;
        });

    public Task<long> CountOnlineAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Guard(() => Db.SortedSetLengthAsync(Online, now.ToUnixTimeMilliseconds(), double.PositiveInfinity, Exclude.Start));

    public Task<IReadOnlyList<Guid>> GetOnlineAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        Guard<IReadOnlyList<Guid>>(async () =>
        {
            var members = await Db.SortedSetRangeByScoreAsync(
                Online, now.ToUnixTimeMilliseconds(), double.PositiveInfinity, Exclude.Start, Order.Descending, take: limit);
            return members.Select(m => Guid.Parse((string)m!)).ToList();
        });

    public Task<IReadOnlySet<Guid>> FilterOnlineAsync(IReadOnlyCollection<Guid> playerIds, DateTimeOffset now, CancellationToken cancellationToken) =>
        Guard<IReadOnlySet<Guid>>(async () =>
        {
            var ids = playerIds.ToArray();
            var scores = await Db.SortedSetScoresAsync(Online, [.. ids.Select(Member)]);
            var cutoff = now.ToUnixTimeMilliseconds();
            return ids.Where((_, i) => scores[i] > cutoff).ToHashSet();
        });

    public Task<long?> SweepAsync(DateTimeOffset now, TimeSpan interval, CancellationToken cancellationToken) =>
        Guard(async () =>
        {
            // The lock lasts slightly less than the interval, so the next tick (on any instance) can take it.
            var lockMs = Math.Max(50, (long)(interval.TotalMilliseconds * 0.9));
            var result = (long)await Db.ScriptEvaluateAsync(
                SweepScript, [Online, Version, Broadcast, SweepLock], [Prefix, now.ToUnixTimeMilliseconds(), lockMs]);
            return result >= 0 ? result : (long?)null;
        });

    private static RedisValue Member(Guid playerId) => playerId.ToString();

    private static async Task<T> Guard<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException or RedisConnectionException)
        {
            throw new PresenceStoreUnavailableException("Presence store unavailable.", exception);
        }
    }
}
