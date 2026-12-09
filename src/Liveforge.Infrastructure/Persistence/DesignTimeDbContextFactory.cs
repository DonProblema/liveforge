using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Liveforge.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to create migrations; never at runtime.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<LiveforgeDbContext>
{
    public LiveforgeDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<LiveforgeDbContext>()
            .UseNpgsql("Host=localhost;Database=liveforge", DbContextOptionsExtensions.ConfigureNpgsql);
        builder.UseLiveforgeConventions();

        return new LiveforgeDbContext(builder.Options);
    }
}
