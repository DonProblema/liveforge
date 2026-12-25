using Liveforge.Application.Accounts;

namespace Liveforge.Api.Common;

/// <summary>
/// <c>Accounts:GuestsOnly</c> makes a server fit to be open to strangers, such as a public demo: nobody can leave an
/// email there, and nobody can put a name of their own on a leaderboard that everybody sees. Off by default.
/// </summary>
internal static class GuestsOnly
{
    public const string Key = "Accounts:GuestsOnly";

    /// <summary>Refuses the endpoint with <c>403 accounts.guests_only</c> while the setting is on.</summary>
    public static RouteHandlerBuilder RefusedWhenGuestsOnly(this RouteHandlerBuilder endpoint) =>
        endpoint
            .AddEndpointFilter(async (context, next) =>
                IsOn(context.HttpContext) ? AccountErrors.GuestsOnly.ToProblem() : await next(context))
            .ProducesProblem(StatusCodes.Status403Forbidden);

    public static bool IsOn(HttpContext httpContext) =>
        httpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>(Key);
}
