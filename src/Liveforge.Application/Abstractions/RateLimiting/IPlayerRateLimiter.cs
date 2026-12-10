namespace Liveforge.Application.Abstractions.RateLimiting;

/// <summary>
/// A token bucket per player: <see cref="Burst"/> requests at once, then one every <see cref="EmissionInterval"/>.
/// </summary>
/// <param name="Name">Policy name; part of the storage key, so each policy has its own buckets.</param>
public sealed record PlayerRateLimitPolicy(string Name, int Burst, TimeSpan EmissionInterval);

public sealed record RateLimitDecision(bool IsAllowed, TimeSpan RetryAfter)
{
    public static readonly RateLimitDecision Allowed = new(true, TimeSpan.Zero);
}

/// <summary>
/// Rate limits shared by all API instances, so the limit holds no matter which instance a request reaches.
/// </summary>
public interface IPlayerRateLimiter
{
    Task<RateLimitDecision> TryAcquireAsync(PlayerRateLimitPolicy policy, Guid playerId, CancellationToken cancellationToken);
}
