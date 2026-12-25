using Liveforge.Application.Abstractions.Authentication;
using Liveforge.Application.Abstractions.Leaderboards;
using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Application.Abstractions.Persistence;
using Liveforge.Application.Abstractions.Presence;
using Liveforge.Application.Abstractions.RateLimiting;
using Liveforge.Infrastructure.Authentication;
using Liveforge.Infrastructure.Leaderboards;
using Liveforge.Infrastructure.Matchmaking;
using Liveforge.Infrastructure.Persistence;
using Liveforge.Infrastructure.Persistence.Caching;
using Liveforge.Infrastructure.Persistence.Repositories;
using Liveforge.Infrastructure.Presence;
using Liveforge.Infrastructure.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Liveforge.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Connection name of the Postgres database, as declared in the Aspire AppHost.</summary>
    public const string DatabaseConnectionName = "liveforge";

    /// <summary>Connection name of the Redis instance, as declared in the Aspire AppHost.</summary>
    public const string RedisConnectionName = "redis";

    /// <summary>
    /// Registers Postgres (EF Core) and Redis using the Aspire client integrations, which add
    /// health checks, retries and OpenTelemetry instrumentation for both.
    /// </summary>
    public static IHostApplicationBuilder AddInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNpgsqlDbContext<LiveforgeDbContext>(
            DatabaseConnectionName,
            configureDbContextOptions: options => options
                .UseNpgsql(DbContextOptionsExtensions.ConfigureNpgsql)
                .UseLiveforgeConventions());
        builder.AddRedisClient(RedisConnectionName);

        builder.Services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        builder.Services.AddScoped<IPlayerRepository, PlayerRepository>();
        builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        builder.Services.AddScoped<IDeviceCredentialRepository, DeviceCredentialRepository>();

        // Lookups that rarely change are cached per instance (decorators over the EF repositories).
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<LeaderboardRepository>();
        builder.Services.AddScoped<ILeaderboardRepository, CachedLeaderboardRepository>();
        builder.Services.AddScoped<SeasonRepository>();
        builder.Services.AddScoped<ISeasonRepository, CachedSeasonRepository>();
        builder.Services.AddScoped<IScoreEntryStore, ScoreEntryStore>();
        builder.Services.AddScoped<IRankingStore, RedisRankingStore>();
        builder.Services.AddScoped<IMatchSessionRepository, MatchSessionRepository>();
        builder.Services.AddScoped<IDuelRepository, DuelRepository>();
        builder.Services.AddScoped<IPlayerRatingRepository, PlayerRatingRepository>();
        builder.Services.AddScoped<IWalletRepository, WalletRepository>();
        builder.Services.AddScoped<IStoreCatalog, StoreCatalog>();
        builder.Services.AddScoped<IInventoryRepository, InventoryRepository>();
        builder.Services.AddScoped<IPurchaseRepository, PurchaseRepository>();
        builder.Services.AddScoped<IRewardRepository, RewardRepository>();
        builder.Services.AddScoped<IDailyStreakRepository, DailyStreakRepository>();
        builder.Services.AddScoped<ISeasonPrizeStore, SeasonPrizeStore>();
        builder.Services.AddSingleton<IPlayerRateLimiter, RedisPlayerRateLimiter>();
        builder.Services.AddSingleton<IPresenceStore, RedisPresenceStore>();
        builder.Services.AddSingleton<MatchmakingSignal>();
        builder.Services.AddSingleton<IMatchmakingStore, RedisMatchmakingStore>();
        builder.Services.AddHostedService<MatchmakingService>();
        builder.Services.AddOptions<SeasonRolloverOptions>()
            .BindConfiguration(SeasonRolloverOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddHostedService<SeasonRolloverService>();

        builder.Services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
        builder.Services.AddSingleton<SigningKeyProvider>();
        builder.Services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        builder.Services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();

        return builder;
    }
}
