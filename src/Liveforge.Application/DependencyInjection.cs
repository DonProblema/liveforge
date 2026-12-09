using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.Application;

public static class DependencyInjection
{
    /// <summary>Registers use-case handlers. Each feature slice adds its own registrations here.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services) => services;
}
