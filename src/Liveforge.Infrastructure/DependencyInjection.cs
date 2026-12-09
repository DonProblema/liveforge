using Liveforge.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;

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
        builder.AddNpgsqlDbContext<LiveforgeDbContext>(DatabaseConnectionName);
        builder.AddRedisClient(RedisConnectionName);

        return builder;
    }
}
