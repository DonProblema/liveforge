using Microsoft.EntityFrameworkCore;

namespace Liveforge.Infrastructure.Persistence;

internal static class DbContextOptionsExtensions
{
    /// <summary>Options shared by the runtime and the design-time (migrations) DbContext.</summary>
    public static DbContextOptionsBuilder UseLiveforgeConventions(this DbContextOptionsBuilder builder) =>
        builder.UseSnakeCaseNamingConvention();

    public static void ConfigureNpgsql(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__ef_migrations_history", LiveforgeDbContext.Schema);
}
