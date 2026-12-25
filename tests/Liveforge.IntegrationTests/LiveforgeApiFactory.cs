using Liveforge.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(Liveforge.IntegrationTests.LiveforgeApiFactory))]

namespace Liveforge.IntegrationTests;

/// <summary>
/// Boots the real API against throwaway Postgres and Redis containers, once per test run.
/// No in-memory fakes: concurrency, transactions and Redis semantics are what we need to test.
/// Tests share the database, so each one creates its own players (unique emails).
/// </summary>
public sealed class LiveforgeApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly Lock _derivedFactoriesLock = new();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine").Build();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());

        // Start the host now so it applies migrations before any test runs. Otherwise test classes running in
        // parallel (and derived factories from WithWebHostBuilder) would race to migrate the same database.
        _ = Server;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.DatabaseConnectionName}", _postgres.GetConnectionString());
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.RedisConnectionName}", _redis.GetConnectionString());

        // All TestServer requests share one "client IP"; keep the auth limit out of the way by default.
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "10000");

        // Tests share one database and close their own seasons explicitly; a background job closing
        // "every ended season" would interfere across tests.
        builder.UseSetting("Leaderboards:Rollover:Enabled", "false");

        // Tests wait for rounds of matchmaking to happen (or not to).
        builder.UseSetting("Matchmaking:TickInterval", "00:00:00.200");

        // Many tests play as the same kind of client; RateLimitTests lowers these to check the limiter itself.
        foreach (var policy in new[] { "StartMatch", "SubmitScore", "FindOpponent", "Purchase", "ClaimReward" })
        {
            builder.UseSetting($"RateLimiting:Players:{policy}:Burst", "1000");
            builder.UseSetting($"RateLimiting:Players:{policy}:PermitsPerMinute", "60000");
        }
    }

    public string RedisConnectionString => _redis.GetConnectionString();

    /// <summary>
    /// <see cref="WebApplicationFactory{TEntryPoint}.WithWebHostBuilder"/>, serialised. The base class records derived
    /// factories in a list that is not thread-safe, and test classes run in parallel: concurrent calls could corrupt
    /// it and make the fixture's disposal fail intermittently.
    /// </summary>
    public WebApplicationFactory<Program> WithSettings(Action<IWebHostBuilder> configure)
    {
        lock (_derivedFactoriesLock)
        {
            return WithWebHostBuilder(configure);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
    }
}
