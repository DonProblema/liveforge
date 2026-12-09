using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    /// <summary>
    /// Applies pending migrations. Only for local development and tests: in production migrations run as a
    /// separate deployment step, so several API instances never race to migrate on startup.
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<LiveforgeDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken);
    }
}
