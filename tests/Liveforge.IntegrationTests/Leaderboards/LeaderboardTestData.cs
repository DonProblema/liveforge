using System.Text.Json;
using System.Text.Json.Serialization;
using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.Domain.Players;
using Liveforge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Liveforge.IntegrationTests.Leaderboards;

/// <summary>
/// Arranges leaderboard scenarios through the application's own services. Score submission (with validation)
/// arrives in a later PR; until then scores are recorded through the use case the endpoint will call.
/// Every test gets its own leaderboard, so tests can share the database and run in parallel.
/// </summary>
internal sealed class LeaderboardTestData(IServiceProvider services)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<string> CreateLeaderboardAsync(SortOrder sortOrder = SortOrder.HigherIsBetter, ScoreRules? rules = null)
    {
        var key = $"test-{Guid.NewGuid():N}"[..20];
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<CreateLeaderboardHandler>().HandleAsync(
            new CreateLeaderboardCommand(key, "Test board", sortOrder, ResetSchedule.Weekly, rules), Ct);
        result.IsSuccess.ShouldBeTrue();
        return key;
    }

    public async Task<List<Guid>> CreatePlayersAsync(int count)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        var players = Enumerable.Range(1, count)
            .Select(i => Player.CreateGuest(DisplayName.Create($"Player {i:D3}").Value, DateTimeOffset.UtcNow))
            .ToList();
        db.Players.AddRange(players);
        await db.SaveChangesAsync(Ct);
        return players.Select(p => p.Id).ToList();
    }

    public async Task<RecordedScore> RecordAsync(string key, Guid playerId, long score, DateTimeOffset? achievedAt = null)
    {
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<RecordScoreHandler>().HandleAsync(
            new RecordScoreCommand(key, playerId, score, achievedAt ?? DateTimeOffset.UtcNow), Ct);
        result.IsSuccess.ShouldBeTrue(result.Error?.Code);
        return result.Value;
    }

    public async Task<Season> CurrentSeasonAsync(string key)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        var leaderboard = await db.Leaderboards.AsNoTracking().SingleAsync(l => l.Key == LeaderboardKey.FromTrusted(key), Ct);
        return await db.Seasons.AsNoTracking().Where(s => s.LeaderboardId == leaderboard.Id).OrderByDescending(s => s.Number).FirstAsync(Ct);
    }

    public async Task<bool> CloseSeasonAsync(string key)
    {
        var season = await CurrentSeasonAsync(key);
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IScoreEntryStore>()
            .CloseSeasonAsync(season, SortOrder.HigherIsBetter, DateTimeOffset.UtcNow, Ct);
    }

    public async Task<Dictionary<Guid, int?>> FinalRanksAsync(string key)
    {
        var season = await CurrentSeasonAsync(key);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        return await db.ScoreEntries.AsNoTracking().Where(e => e.SeasonId == season.Id).ToDictionaryAsync(e => e.PlayerId, e => e.FinalRank, Ct);
    }

    /// <summary>Simulates Redis losing a season's data (restart without persistence, failover, eviction, flush).</summary>
    public async Task WipeRedisRankingAsync(string key)
    {
        var season = await CurrentSeasonAsync(key);
        var redis = services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        await redis.KeyDeleteAsync([$"lf:rank:{{{season.Id:N}}}", $"lf:rank:{{{season.Id:N}}}:ready"]);
    }

    public async Task<long> RedisMembersAsync(string key)
    {
        var season = await CurrentSeasonAsync(key);
        return await services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().SortedSetLengthAsync($"lf:rank:{{{season.Id:N}}}");
    }
}
