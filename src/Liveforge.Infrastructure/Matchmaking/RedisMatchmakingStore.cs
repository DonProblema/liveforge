using System.Globalization;
using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Domain.Matchmaking;
using StackExchange.Redis;

namespace Liveforge.Infrastructure.Matchmaking;

/// <summary>
/// The matchmaking queue in Redis, changed only by Lua scripts (each script is atomic):
/// <list type="bullet">
/// <item><c>t:{player}</c>: a hash, the player's only ticket. It expires unless renewed. A <c>duel</c> field means
/// they were paired and are no longer waiting.</item>
/// <item><c>q:{mode}</c>: a sorted set, member = player id, score = when they joined (Unix ms). It is only an index of
/// the tickets: an entry whose ticket is gone, paired or for another mode is ignored and removed when read.</item>
/// <item><c>modes</c>: the modes whose queue may not be empty.</item>
/// </list>
/// Every key shares the <c>{matchmaking}</c> hash tag, so the scripts also run on Redis Cluster. "One ticket per
/// player" spans modes, which is why the modes are not spread over slots.
/// </summary>
internal sealed class RedisMatchmakingStore(IConnectionMultiplexer redis, MatchmakingSignal signal) : IMatchmakingStore
{
    private const string Prefix = "lf:{matchmaking}:";
    private static readonly RedisKey Modes = Prefix + "modes";
    private static readonly RedisKey TickLock = Prefix + "tick-lock";

    /// <summary>
    /// KEYS: ticket, queue, modes. ARGV: player, ticket id, mode, rating, queued at, lease ms.
    /// Returns the player's ticket: the existing one if there was any, or the new one.
    /// </summary>
    private const string EnqueueScript = """
        local existing = redis.call('HMGET', KEYS[1], 'id', 'mode', 'rating', 'queuedAt', 'duel')
        if existing[1] then
          if not existing[5] then redis.call('PEXPIRE', KEYS[1], ARGV[6]) end
          return existing
        end
        redis.call('HSET', KEYS[1], 'id', ARGV[2], 'mode', ARGV[3], 'rating', ARGV[4], 'queuedAt', ARGV[5])
        redis.call('PEXPIRE', KEYS[1], ARGV[6])
        redis.call('ZADD', KEYS[2], ARGV[5], ARGV[1])
        redis.call('SADD', KEYS[3], ARGV[3])
        return { ARGV[2], ARGV[3], ARGV[4], ARGV[5], false }
        """;

    /// <summary>KEYS: ticket. ARGV: lease ms. A paired ticket is returned but keeps its own expiry.</summary>
    private const string RenewScript = """
        local ticket = redis.call('HMGET', KEYS[1], 'id', 'mode', 'rating', 'queuedAt', 'duel')
        if ticket[1] and not ticket[5] then redis.call('PEXPIRE', KEYS[1], ARGV[1]) end
        return ticket
        """;

    /// <summary>KEYS: ticket. ARGV: prefix, player. Returns 'none', 'removed' or the duel id if it was too late.</summary>
    private const string CancelScript = """
        local ticket = redis.call('HMGET', KEYS[1], 'mode', 'duel')
        if not ticket[1] then return 'none' end
        if ticket[2] then return ticket[2] end
        redis.call('DEL', KEYS[1])
        redis.call('ZREM', ARGV[1] .. 'q:' .. ticket[1], ARGV[2])
        return 'removed'
        """;

    /// <summary>
    /// KEYS: queue, modes. ARGV: prefix, mode, limit. Returns player, ticket id, rating, queued at for each player
    /// waiting, longest wait first.
    /// </summary>
    private const string WaitingScript = """
        local waiting = {}
        for _, player in ipairs(redis.call('ZRANGE', KEYS[1], 0, ARGV[3] - 1)) do
          local ticket = redis.call('HMGET', ARGV[1] .. 't:' .. player, 'id', 'mode', 'rating', 'queuedAt', 'duel')
          if ticket[1] and ticket[2] == ARGV[2] and not ticket[5] then
            waiting[#waiting + 1] = player
            waiting[#waiting + 1] = ticket[1]
            waiting[#waiting + 1] = ticket[3]
            waiting[#waiting + 1] = ticket[4]
          else
            redis.call('ZREM', KEYS[1], player)
          end
        end
        if redis.call('EXISTS', KEYS[1]) == 0 then redis.call('SREM', KEYS[2], ARGV[2]) end
        return waiting
        """;

    /// <summary>
    /// Both or neither. KEYS: queue, ticket 1, ticket 2. ARGV: duel id, hold ms, player 1, ticket id 1, player 2,
    /// ticket id 2.
    /// </summary>
    private const string ClaimScript = """
        for i = 1, 2 do
          local ticket = redis.call('HMGET', KEYS[i + 1], 'id', 'duel')
          if ticket[1] ~= ARGV[2 + 2 * i] or ticket[2] then return 0 end
        end
        for i = 1, 2 do
          redis.call('HSET', KEYS[i + 1], 'duel', ARGV[1])
          redis.call('PEXPIRE', KEYS[i + 1], ARGV[2])
          redis.call('ZREM', KEYS[1], ARGV[1 + 2 * i])
        end
        return 1
        """;

    /// <summary>KEYS: tickets. ARGV: duel id, expiry ms.</summary>
    private const string ConfirmScript = """
        for _, key in ipairs(KEYS) do
          if redis.call('HGET', key, 'duel') == ARGV[1] then redis.call('PEXPIRE', key, ARGV[2]) end
        end
        """;

    /// <summary>KEYS: queue, modes, ticket 1, ticket 2. ARGV: duel id, lease ms, mode, player 1, player 2.</summary>
    private const string ReturnScript = """
        for i = 1, 2 do
          local key = KEYS[2 + i]
          if redis.call('HGET', key, 'duel') == ARGV[1] then
            redis.call('HDEL', key, 'duel')
            redis.call('PEXPIRE', key, ARGV[2])
            redis.call('ZADD', KEYS[1], redis.call('HGET', key, 'queuedAt'), ARGV[3 + i])
            redis.call('SADD', KEYS[2], ARGV[3])
          end
        end
        """;

    /// <summary>KEYS: ticket. ARGV: duel id.</summary>
    private const string ForgetScript = """
        if redis.call('HGET', KEYS[1], 'duel') == ARGV[1] then redis.call('DEL', KEYS[1]) end
        """;

    private IDatabase Db => redis.GetDatabase();

    public async Task<QueueTicket> EnqueueAsync(QueueTicket ticket, TimeSpan lease, CancellationToken cancellationToken) =>
        WakeIfWaiting(await Guard(async () => ParseTicket(ticket.PlayerId, await Db.ScriptEvaluateAsync(
            EnqueueScript,
            [TicketKey(ticket.PlayerId), QueueKey(ticket.LeaderboardId), Modes],
            [
                Id(ticket.PlayerId), Id(ticket.TicketId), Id(ticket.LeaderboardId), ticket.Rating,
                ticket.QueuedAt.ToUnixTimeMilliseconds(), Ms(lease),
            ]))))!;

    public async Task<QueueTicket?> RenewAsync(Guid playerId, TimeSpan lease, CancellationToken cancellationToken) =>
        WakeIfWaiting(await Guard(async () =>
            ParseTicket(playerId, await Db.ScriptEvaluateAsync(RenewScript, [TicketKey(playerId)], [Ms(lease)]))));

    public Task<CancelOutcome> CancelAsync(Guid playerId, CancellationToken cancellationToken) =>
        Guard(async () => (string)(await Db.ScriptEvaluateAsync(CancelScript, [TicketKey(playerId)], [Prefix, Id(playerId)]))! switch
        {
            "none" => new CancelOutcome(false, null),
            "removed" => new CancelOutcome(true, null),
            var duelId => new CancelOutcome(false, ParseId(duelId)),
        });

    public Task<bool> TryBeginTickAsync(TimeSpan interval, CancellationToken cancellationToken) =>
        // The lock lasts slightly less than the interval, so the next tick (on any instance) can take it.
        Guard(() => Db.StringSetAsync(TickLock, "1", interval * 0.9, When.NotExists));

    public Task<IReadOnlyList<Guid>> GetModesAsync(CancellationToken cancellationToken) =>
        Guard<IReadOnlyList<Guid>>(async () => [.. (await Db.SetMembersAsync(Modes)).Select(m => ParseId(m!))]);

    public Task<IReadOnlyList<WaitingPlayer>> GetWaitingAsync(Guid leaderboardId, int limit, CancellationToken cancellationToken) =>
        Guard<IReadOnlyList<WaitingPlayer>>(async () =>
        {
            var values = (RedisValue[])(await Db.ScriptEvaluateAsync(
                WaitingScript, [QueueKey(leaderboardId), Modes], [Prefix, Id(leaderboardId), limit]))!;
            return [.. values.Chunk(4).Select(v => new WaitingPlayer(ParseId(v[1]!), ParseId(v[0]!), (int)v[2], ParseTime(v[3])))];
        });

    public Task<bool> TryClaimAsync(Guid leaderboardId, Pair pair, Guid duelId, TimeSpan holdFor, CancellationToken cancellationToken) =>
        Guard(async () => (int)await Db.ScriptEvaluateAsync(
            ClaimScript,
            [QueueKey(leaderboardId), TicketKey(pair.First.PlayerId), TicketKey(pair.Second.PlayerId)],
            [
                Id(duelId), Ms(holdFor),
                Id(pair.First.PlayerId), Id(pair.First.TicketId),
                Id(pair.Second.PlayerId), Id(pair.Second.TicketId),
            ]) == 1);

    public Task ConfirmAsync(Pair pair, Guid duelId, TimeSpan keepFor, CancellationToken cancellationToken) =>
        Guard(() => Db.ScriptEvaluateAsync(
            ConfirmScript, [TicketKey(pair.First.PlayerId), TicketKey(pair.Second.PlayerId)], [Id(duelId), Ms(keepFor)]));

    public Task ReturnAsync(Guid leaderboardId, Pair pair, Guid duelId, TimeSpan lease, CancellationToken cancellationToken) =>
        Guard(() => Db.ScriptEvaluateAsync(
            ReturnScript,
            [QueueKey(leaderboardId), Modes, TicketKey(pair.First.PlayerId), TicketKey(pair.Second.PlayerId)],
            [Id(duelId), Ms(lease), Id(leaderboardId), Id(pair.First.PlayerId), Id(pair.Second.PlayerId)]));

    public Task ForgetDuelAsync(Guid playerId, Guid duelId, CancellationToken cancellationToken) =>
        Guard(() => Db.ScriptEvaluateAsync(ForgetScript, [TicketKey(playerId)], [Id(duelId)]));

    /// <summary>
    /// The job of this instance may be resting. Polling wakes it too, so a player whose first instance went away is
    /// looked after by the one that answers them now.
    /// </summary>
    private QueueTicket? WakeIfWaiting(QueueTicket? ticket)
    {
        if (ticket is { DuelId: null })
        {
            signal.Raise();
        }

        return ticket;
    }

    private static QueueTicket? ParseTicket(Guid playerId, RedisResult result)
    {
        var values = (RedisValue[])result!;
        return values[0].IsNull
            ? null
            : new QueueTicket(
                ParseId(values[0]!),
                playerId,
                ParseId(values[1]!),
                (int)values[2],
                ParseTime(values[3]),
                values[4].IsNull ? null : ParseId(values[4]!));
    }

    private static RedisKey TicketKey(Guid playerId) => $"{Prefix}t:{playerId:N}";

    private static RedisKey QueueKey(Guid leaderboardId) => $"{Prefix}q:{leaderboardId:N}";

    private static RedisValue Id(Guid id) => id.ToString("N");

    private static Guid ParseId(string id) => Guid.ParseExact(id, "N");

    private static long Ms(TimeSpan duration) => (long)duration.TotalMilliseconds;

    private static DateTimeOffset ParseTime(RedisValue unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixMs.ToString(), CultureInfo.InvariantCulture));

    private static async Task<T> Guard<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            throw new MatchmakingStoreUnavailableException("Matchmaking queue unavailable.", exception);
        }
    }
}
