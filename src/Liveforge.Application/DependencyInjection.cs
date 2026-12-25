using Liveforge.Application.Abstractions.Realtime;
using Liveforge.Application.Accounts;
using Liveforge.Application.Economy;
using Liveforge.Application.Leaderboards;
using Liveforge.Application.Matches;
using Liveforge.Application.Matchmaking;
using Liveforge.Application.Presence;
using Liveforge.Application.Rewards;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

        // Leaderboards
        services.AddScoped<RankingReader>();
        services.AddScoped<LeaderboardQueryContext>();
        services.AddScoped<CreateLeaderboardHandler>();
        services.AddScoped<ListLeaderboardsHandler>();
        services.AddScoped<RecordScoreHandler>();
        // Hosts with live connections (the API) replace this with a real publisher.
        services.TryAddSingleton<ILeaderboardEvents>(NoLeaderboardEvents.Instance);
        services.AddScoped<GetLeaderboardHandler>();
        services.AddScoped<GetPlayerStandingHandler>();
        services.AddScoped<CloseEndedSeasonsHandler>();

        // Matches
        services.AddScoped<StartMatchHandler>();
        services.AddScoped<SubmitScoreHandler>();

        // Matchmaking
        services.AddOptions<MatchmakingOptions>()
            .BindConfiguration(MatchmakingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddSingleton<IMatchmakingEvents>(NoMatchmakingEvents.Instance);
        services.AddScoped<DuelViewFactory>();
        services.AddScoped<FindOpponentHandler>();
        services.AddScoped<GetTicketHandler>();
        services.AddScoped<CancelSearchHandler>();
        services.AddScoped<StartDuelHandler>();
        services.AddScoped<ForfeitDuelHandler>();
        services.AddScoped<GetDuelHandler>();
        services.AddScoped<ListRatingsHandler>();
        services.AddScoped<PairWaitingPlayersHandler>();
        services.AddScoped<SettleDuelsHandler>();

        // Economy
        services.AddScoped<ListOffersHandler>();
        services.AddScoped<GetWalletHandler>();
        services.AddScoped<GetLedgerHandler>();
        services.AddScoped<GetInventoryHandler>();
        services.AddScoped<PurchaseOfferHandler>();

        // Presence
        services.AddOptions<PresenceOptions>()
            .BindConfiguration(PresenceOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<PresenceTracker>();
        services.AddScoped<GetLobbyHandler>();
        services.AddScoped<GetPresenceHandler>();

        // Rewards
        services.AddScoped<ClaimDailyRewardHandler>();
        services.AddScoped<GetDailyRewardStatusHandler>();
        services.AddScoped<ListPendingRewardsHandler>();
        services.AddScoped<ClaimRewardHandler>();
        services.AddScoped<GrantSeasonPrizesHandler>();

        return services;
    }
}
