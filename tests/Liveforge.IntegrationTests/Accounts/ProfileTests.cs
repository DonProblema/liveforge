using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class ProfileTests(LiveforgeApiFactory factory)
{
    private readonly AccountsApi _api = new(factory.CreateClient());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UpdateMe_ChangesOnlyTheProvidedFields()
    {
        var tokens = await _api.RegisterNewPlayerAsync();

        var response = await _api.UpdateMeAsync(tokens.AccessToken, new { avatarId = "knight_02" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var profile = (await response.Content.ReadFromJsonAsync<PlayerProfile>(Ct))!;
        profile.AvatarId.ShouldBe("knight_02");
        profile.DisplayName.ShouldBe("Tester");
    }

    [Fact]
    public async Task UpdateMe_WithInvalidDisplayName_ReturnsBadRequest()
    {
        var tokens = await _api.RegisterNewPlayerAsync();

        var response = await _api.UpdateMeAsync(tokens.AccessToken, new { displayName = "<script>" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("players.invalid_display_name");
    }
}
