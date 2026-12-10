using System.Diagnostics.Metrics;
using Liveforge.Application.Abstractions.RateLimiting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Liveforge.Infrastructure.RateLimiting;

/// <summary>
/// Per-player limits in Redis, shared by every API instance, using GCRA (the generic cell rate algorithm, a token
/// bucket that stores a single timestamp per key). The check-and-update runs as one Lua script, so concurrent
/// requests cannot both take the last token, and it uses Redis' clock, so instance clock skew does not matter.
/// </summary>
/// <remarks>
/// Fails open: if Redis is unreachable the request is allowed and the failure is logged and counted. Refusing every
/// match while Redis is down would be a full outage; letting a few extra matches through is not, because every
/// result is still validated.
/// </remarks>
internal sealed partial class RedisPlayerRateLimiter(IConnectionMultiplexer redis, ILogger<RedisPlayerRateLimiter> logger)
    : IPlayerRateLimiter
{
    // TAT = theoretical arrival time of the next request. A request is allowed if, after adding it, the TAT is
    // no more than burst × interval ahead of now. Returns 0 when allowed, otherwise the milliseconds to wait.
    private const string GcraScript = """
        local t = redis.call('TIME')
        local now = tonumber(t[1]) * 1000 + math.floor(tonumber(t[2]) / 1000)
        local interval = tonumber(ARGV[1])
        local burst = tonumber(ARGV[2])
        local tat = tonumber(redis.call('GET', KEYS[1]))
        if not tat or tat < now then tat = now end
        local allow_at = tat + interval - burst * interval
        if allow_at > now then
          return allow_at - now
        end
        local new_tat = tat + interval
        redis.call('SET', KEYS[1], new_tat, 'PX', new_tat - now)
        return 0
        """;

    private static readonly Meter Meter = new("Liveforge");

    private static readonly Counter<long> StoreFailures = Meter.CreateCounter<long>(
        "liveforge.rate_limit.store_failures", description: "Rate-limit checks that could not reach Redis and were allowed.");

    public async Task<RateLimitDecision> TryAcquireAsync(PlayerRateLimitPolicy policy, Guid playerId, CancellationToken cancellationToken)
    {
        try
        {
            var waitMs = (long)await redis.GetDatabase().ScriptEvaluateAsync(
                GcraScript,
                [new RedisKey($"lf:rl:{policy.Name}:{playerId:N}")],
                [(long)policy.EmissionInterval.TotalMilliseconds, policy.Burst]);

            return waitMs == 0 ? RateLimitDecision.Allowed : new RateLimitDecision(false, TimeSpan.FromMilliseconds(waitMs));
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            StoreFailures.Add(1, new KeyValuePair<string, object?>("policy", policy.Name));
            LogFailOpen(logger, exception, policy.Name);
            return RateLimitDecision.Allowed;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit store unavailable for policy {Policy}; allowing the request")]
    private static partial void LogFailOpen(ILogger logger, Exception exception, string policy);
}
