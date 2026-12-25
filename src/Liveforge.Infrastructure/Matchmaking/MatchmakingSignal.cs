namespace Liveforge.Infrastructure.Matchmaking;

/// <summary>
/// Tells this instance's matchmaking job that somebody is waiting for an opponent. A signal given while the job is
/// working is kept for its next pause, so a player who joins just as it decides to rest is not missed.
/// </summary>
internal sealed class MatchmakingSignal : IDisposable
{
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly Lock _lock = new();

    public void Raise()
    {
        lock (_lock)
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
    }

    /// <summary>Returns when the signal is raised, or after <paramref name="timeout"/>.</summary>
    public async Task WaitAsync(TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timer = new CancellationTokenSource(timeout, timeProvider);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(timer.Token, cancellationToken);
        try
        {
            await _signal.WaitAsync(either.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Nobody called: time to look anyway.
        }
    }

    public void Dispose() => _signal.Dispose();
}
