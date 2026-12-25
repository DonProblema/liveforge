using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class GuestsOnlyTests(LiveforgeApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GuestsOnly_RefusesEmailAccounts()
    {
        await using var demo = GuestsOnlyServer();
        var api = new AccountsApi(demo.CreateClient());
        var guest = (await api.CreateGuestAsync()).Tokens;

        await ShouldBeRefusedAsync(await api.RegisterAsync(AccountsApi.UniqueEmail()));
        await ShouldBeRefusedAsync(await api.LinkAsync(guest.AccessToken, AccountsApi.UniqueEmail()));
    }

    [Fact]
    public async Task GuestsOnly_KeepsTheNameItGave_ButAllowsAnAvatar()
    {
        await using var demo = GuestsOnlyServer();
        var api = new AccountsApi(demo.CreateClient());
        var guest = (await api.CreateGuestAsync()).Tokens;

        await ShouldBeRefusedAsync(await api.UpdateMeAsync(guest.AccessToken, new { displayName = "Anything I want", avatarId = "knight_02" }));
        var changed = await api.UpdateMeAsync(guest.AccessToken, new { avatarId = "knight_02" });

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var profile = (await changed.Content.ReadFromJsonAsync<PlayerProfile>(Ct))!;
        profile.AvatarId.ShouldBe("knight_02");
        profile.DisplayName.ShouldStartWith("Guest-");
    }

    private WebApplicationFactory<Program> GuestsOnlyServer() =>
        factory.WithSettings(builder => builder.UseSetting("Accounts:GuestsOnly", "true"));

    private static async Task ShouldBeRefusedAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("accounts.guests_only");
    }
}
