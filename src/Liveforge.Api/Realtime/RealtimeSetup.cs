using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using StackExchange.Redis;

namespace Liveforge.Api.Realtime;

internal static class RealtimeSetup
{
    public static IServiceCollection AddLiveforgeRealtime(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RealtimeOptions>()
            .BindConfiguration(RealtimeOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // The Redis backplane relays messages between instances, so a player connected to one instance hears about a
        // score submitted on another. Same Redis as the rankings; its channels are prefixed to keep them apart.
        var redis = configuration.GetConnectionString(DependencyInjection.RedisConnectionName)
            ?? throw new InvalidOperationException($"ConnectionStrings:{DependencyInjection.RedisConnectionName} is not configured.");
        services.AddSignalR().AddStackExchangeRedis(redis, options =>
            options.Configuration.ChannelPrefix = RedisChannel.Literal("lf:signalr"));

        // Users are addressed by player id (the token's "sub"), not the default name-identifier claim.
        services.AddSingleton<IUserIdProvider, PlayerIdUserIdProvider>();

        services.AddSingleton<LeaderboardEventQueue>();
        services.Replace(ServiceDescriptor.Singleton<ILeaderboardEvents>(sp => sp.GetRequiredService<LeaderboardEventQueue>()));
        services.Replace(ServiceDescriptor.Singleton<IMatchmakingEvents, MatchmakingNotifier>());
        services.AddHostedService<LeaderboardNotifier>();
        services.AddHostedService<PresenceService>();

        return services;
    }

    public static WebApplication MapLiveforgeHubs(this WebApplication app)
    {
        app.MapHub<LeaderboardHub>(LeaderboardHub.Path);
        app.MapHub<LobbyHub>(LobbyHub.Path);
        return app;
    }

    private sealed class PlayerIdUserIdProvider : IUserIdProvider
    {
        public string? GetUserId(HubConnectionContext connection) =>
            connection.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value is { } sub && Guid.TryParse(sub, out var playerId)
                ? playerId.ToString()
                : null;
    }
}
