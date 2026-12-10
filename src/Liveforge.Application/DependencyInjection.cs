using Liveforge.Application.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace Liveforge.Application;

public static class DependencyInjection
{
    /// <summary>Registers use-case handlers. Each feature slice adds its own registrations here.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddOptions<SessionOptions>()
            .BindConfiguration(SessionOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Accounts
        services.AddScoped<SessionTokenFactory>();
        services.AddScoped<RegisterPlayerHandler>();
        services.AddScoped<LoginPlayerHandler>();
        services.AddScoped<RefreshSessionHandler>();
        services.AddScoped<LogoutHandler>();
        services.AddScoped<GuestLoginHandler>();
        services.AddScoped<LinkAccountHandler>();
        services.AddScoped<GetPlayerProfileHandler>();
        services.AddScoped<UpdatePlayerProfileHandler>();

        return services;
    }
}
