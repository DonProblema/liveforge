using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class GuestAccountTests(LiveforgeApiFactory factory)
{
    private readonly AccountsApi _api = new(factory.CreateClient());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FirstGuestLogin_Returns201WithDeviceSecretAndAGuestProfile()
    {
        var response = await _api.GuestLoginAsync(AccountsApi.UniqueDeviceId());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var session = (await response.Content.ReadFromJsonAsync<GuestSession>(Ct))!;
        session.DeviceSecret.ShouldNotBeNullOrWhiteSpace();

        var me = (await (await _api.GetMeAsync(session.Tokens.AccessToken)).Content.ReadFromJsonAsync<PlayerProfile>(Ct))!;
        me.IsGuest.ShouldBeTrue();
        me.Email.ShouldBeNull();
        me.DisplayName.ShouldStartWith("Guest-");
    }

    [Fact]
    public async Task ReturningGuest_WithDeviceSecret_Gets200AndTheSameAccount()
    {
        var deviceId = AccountsApi.UniqueDeviceId();
        var first = (await (await _api.GuestLoginAsync(deviceId)).Content.ReadFromJsonAsync<GuestSession>(Ct))!;

        var response = await _api.GuestLoginAsync(deviceId, first.DeviceSecret);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var second = (await response.Content.ReadFromJsonAsync<GuestSession>(Ct))!;
        second.Tokens.PlayerId.ShouldBe(first.Tokens.PlayerId);
        second.DeviceSecret.ShouldBeNull();
    }

    [Fact]
    public async Task KnownDevice_WithoutTheSecret_CannotBeTakenOver()
    {
        var deviceId = AccountsApi.UniqueDeviceId();
        await _api.GuestLoginAsync(deviceId);

        var response = await _api.GuestLoginAsync(deviceId);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("accounts.invalid_device_credentials");
    }

    [Fact]
    public async Task ConcurrentFirstLogins_FromTheSameDevice_CreateExactlyOneGuest()
    {
        var deviceId = AccountsApi.UniqueDeviceId();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _api.GuestLoginAsync(deviceId)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Where(r => r.StatusCode != HttpStatusCode.Created)
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict || r.StatusCode == HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task LinkAccount_KeepsThePlayerIdAndEnablesEmailLogin()
    {
        var guest = await _api.CreateGuestAsync();
        var email = AccountsApi.UniqueEmail();

        var link = await _api.LinkAsync(guest.Tokens.AccessToken, email);

        link.StatusCode.ShouldBe(HttpStatusCode.OK);
        var profile = (await link.Content.ReadFromJsonAsync<PlayerProfile>(Ct))!;
        profile.IsGuest.ShouldBeFalse();
        profile.Id.ShouldBe(guest.Tokens.PlayerId);

        var login = (await (await _api.LoginAsync(email, AccountsApi.DefaultPassword)).Content.ReadFromJsonAsync<AuthTokens>(Ct))!;
        login.PlayerId.ShouldBe(guest.Tokens.PlayerId);
    }

    [Fact]
    public async Task LinkAccount_WithAnEmailThatBelongsToSomeoneElse_Returns409()
    {
        var email = AccountsApi.UniqueEmail();
        await _api.RegisterAsync(email);
        var guest = await _api.CreateGuestAsync();

        var response = await _api.LinkAsync(guest.Tokens.AccessToken, email);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("accounts.email_taken");
    }

    [Fact]
    public async Task LinkAccount_OnAnAccountThatAlreadyHasCredentials_Returns409()
    {
        var registered = await _api.RegisterNewPlayerAsync();

        var response = await _api.LinkAsync(registered.AccessToken, AccountsApi.UniqueEmail());

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("players.already_linked");
    }

    [Fact]
    public async Task LinkAccount_WithoutAToken_Returns401()
    {
        var response = await factory.CreateClient().PostAsJsonAsync(
            "/api/v1/auth/link", new { email = AccountsApi.UniqueEmail(), password = AccountsApi.DefaultPassword }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
