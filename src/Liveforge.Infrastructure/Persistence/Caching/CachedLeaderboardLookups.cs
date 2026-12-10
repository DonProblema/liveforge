using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Domain.Leaderboards;
using Liveforge.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.Caching.Memory;

namespace Liveforge.Infrastructure.Persistence.Caching;

/// <summary>
/// Leaderboard definitions change only when an operator edits them, yet every leaderboard read, score and match
/// looked them up in Postgres. They are kept in memory for a minute per instance.
/// </summary>
/// <remarks>Edits (admin panel, phase 2) take up to <see cref="Ttl"/> to reach every instance.</remarks>
internal sealed class CachedLeaderboardRepository(LeaderboardRepository inner, IMemoryCache cache) : ILeaderboardRepository
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(1);

    public Task<Leaderboard?> GetByKeyAsync(LeaderboardKey key, CancellationToken cancellationToken) =>
        GetOrLoadAsync(("leaderboard-key", key.Value), () => inner.GetByKeyAsync(key, cancellationToken));

    public Task<Leaderboard?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        GetOrLoadAsync(("leaderboard-id", id), () => inner.GetByIdAsync(id, cancellationToken));

    public Task<IReadOnlyList<Leaderboard>> GetAllAsync(CancellationToken cancellationToken) => inner.GetAllAsync(cancellationToken);

    public void Add(Leaderboard leaderboard) => inner.Add(leaderboard);

    private async Task<Leaderboard?> GetOrLoadAsync(object key, Func<Task<Leaderboard?>> load)
    {
        if (cache.TryGetValue(key, out Leaderboard? cached))
        {
            return cached;
        }

        // Misses are not cached, so a leaderboard created a moment ago is found on the next request.
        var leaderboard = await load();
        if (leaderboard is not null)
        {
            cache.Set(key, leaderboard, Ttl);
        }

        return leaderboard;
    }
}

/// <summary>
/// The current season of a leaderboard is the same row for a week or a month, yet every read and score looked it up
/// (or tried to open it). It is kept in memory for at most <see cref="Ttl"/>, and never past the end of its window.
/// </summary>
/// <remarks>
/// A cached season may still say "active" for a few seconds after the rollover job closed it. That is safe: reads
/// keep coming from the same ranking, and writes do not trust it, because the score upsert checks the season status
/// itself (see <c>ScoreEntryStore.SubmitBestAsync</c>).
/// </remarks>
internal sealed class CachedSeasonRepository(SeasonRepository inner, IMemoryCache cache, TimeProvider timeProvider) : ISeasonRepository
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public async Task<Season> GetOrOpenAsync(Leaderboard leaderboard, SeasonWindow window, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var key = ("season", leaderboard.Id, window.StartsAt);
        if (cache.TryGetValue(key, out Season? cached) && cached is not null)
        {
            return cached;
        }

        var season = await inner.GetOrOpenAsync(leaderboard, window, now, cancellationToken);
        var untilWindowEnds = season.EndsAt - timeProvider.GetUtcNow();
        if (untilWindowEnds > TimeSpan.Zero)
        {
            cache.Set(key, season, untilWindowEnds < Ttl ? untilWindowEnds : Ttl);
        }

        return season;
    }

    public Task<Season?> GetByNumberAsync(Guid leaderboardId, int number, CancellationToken cancellationToken) =>
        inner.GetByNumberAsync(leaderboardId, number, cancellationToken);

    public Task<IReadOnlyList<Season>> GetEndedActiveAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        inner.GetEndedActiveAsync(now, cancellationToken);
}
