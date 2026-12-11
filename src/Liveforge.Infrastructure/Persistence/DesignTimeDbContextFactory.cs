using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Liveforge.Infrastructure.Persistence;

/// <summary>
/// Used only by <c>dotnet ef</c> and by the migrations bundle built from it; never by the API at runtime.
/// </summary>
/// <remarks>
/// The bundle takes its connection string from <c>ConnectionStrings__liveforge</c>, the same variable the API reads,
/// so a deploy job can pass it as a secret environment variable instead of a <c>--connection</c> argument, which
/// would be visible in the job's definition. <c>--connection</c> still overrides it.
/// </remarks>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<LiveforgeDbContext>
{
    private const string ConnectionStringVariable = "ConnectionStrings__liveforge";
    private const string LocalConnectionString = "Host=localhost;Database=liveforge";

    public LiveforgeDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        var builder = new DbContextOptionsBuilder<LiveforgeDbContext>()
            .UseNpgsql(
                string.IsNullOrWhiteSpace(connectionString) ? LocalConnectionString : connectionString,
                DbContextOptionsExtensions.ConfigureNpgsql);
        builder.UseLiveforgeConventions();

        return new LiveforgeDbContext(builder.Options);
    }
}
