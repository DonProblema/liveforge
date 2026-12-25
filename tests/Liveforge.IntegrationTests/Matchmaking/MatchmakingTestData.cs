using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Matchmaking;
using Liveforge.Infrastructure.Persistence;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Liveforge.IntegrationTests.Matchmaking;

/// <summary>Arranges what the API does not let a client do: set levels, move clocks, lose Redis data.</summary>
internal sealed class MatchmakingTestData(IServiceProvider services)
{
    /// <summary>Accepts any score at once, so tests can finish a duel without waiting for a minimum duration.</summary>
    private static readonly ScoreRules InstantRules =
        ScoreRules.Create(0, 1_000_000, null, false, TimeSpan.Zero, TimeSpan.FromMinutes(5)).Value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public IMatchmakingStore Store => services.GetRequiredService<IMatchmakingStore>();

    /// <summary>Every test queues in its own mode, so tests never steal each other's players.</summary>
    public Task<string> CreateModeAsync() => new LeaderboardTestData(services).CreateLeaderboardAsync(rules: InstantRules);

    public Task<Guid> ModeIdAsync(string key) => WithDbAsync(db =>
        db.Leaderboards.Where(l => l.Key == LeaderboardKey.FromTrusted(key)).Select(l => l.Id).SingleAsync(Ct));

    public async Task SetRatingAsync(string key, Guid playerId, int rating)
    {
        var modeId = await ModeIdAsync(key);
        await WithDbAsync(async db =>
        {
            db.PlayerRatings.Add(PlayerRating.Start(playerId, modeId));
            await db.SaveChangesAsync(Ct);
            return await db.PlayerRatings.Where(r => r.PlayerId == playerId && r.LeaderboardId == modeId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Rating, rating), Ct);
        });
    }

    /// <summary>As if the time to start had run out a while ago.</summary>
    public Task ExpireStartAsync(Guid duelId) => WithDbAsync(db =>
        db.Duels.Where(d => d.Id == duelId).ExecuteUpdateAsync(set => set.SetProperty(d => d.StartBy, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));

    /// <summary>How many duels each player of a mode was paired in.</summary>
    public async Task<Dictionary<Guid, int>> DuelsPerPlayerAsync(string key)
    {
        var modeId = await ModeIdAsync(key);
        var players = await WithDbAsync(db =>
            db.Duels.Where(d => d.LeaderboardId == modeId).SelectMany(d => d.Players).Select(p => p.PlayerId).ToListAsync(Ct));
        return players.CountBy(id => id).ToDictionary();
    }

    /// <summary>Redis restarts without persistence, as far as this player is concerned.</summary>
    public Task LoseTicketAsync(Guid playerId) =>
        services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().KeyDeleteAsync($"lf:{{matchmaking}}:t:{playerId:N}");

    public async Task<T> RunAsync<THandler, T>(Func<THandler, Task<T>> action) where THandler : notnull
    {
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<THandler>());
    }

    private Task<T> WithDbAsync<T>(Func<LiveforgeDbContext, Task<T>> action) => RunAsync(action);
}
