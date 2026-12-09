using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Accounts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class AuthenticationTests(LiveforgeApiFactory factory)
{
    private readonly AccountsApi _api = new(factory.CreateClient());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_ReturnsCreatedWithTokensThatAuthenticateThePlayer()
    {
        var email = AccountsApi.UniqueEmail();

        var response = await _api.RegisterAsync(email, displayName: "Ana");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location!.ToString().ShouldBe("/api/v1/players/me");
        var tokens = (await response.Content.ReadFromJsonAsync<AuthTokens>(Ct))!;

        var me = await (await _api.GetMeAsync(tokens.AccessToken)).Content.ReadFromJsonAsync<PlayerProfile>(Ct);
        me!.Id.ShouldBe(tokens.PlayerId);
        me.DisplayName.ShouldBe("Ana");
        me.Email.ShouldBe(email);
        me.AvatarId.ShouldBe("default");
    }

    [Fact]
    public async Task Register_WithTakenEmail_ReturnsConflictWithStableErrorCode()
    {
        var email = AccountsApi.UniqueEmail();
        await _api.RegisterAsync(email);

        var response = await _api.RegisterAsync(email.ToUpperInvariant());

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        problem!.Extensions["code"]!.ToString().ShouldBe("accounts.email_taken");
    }

    [Fact]
    public async Task Register_ConcurrentlyWithTheSameEmail_CreatesExactlyOneAccount()
    {
        var email = AccountsApi.UniqueEmail();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _api.RegisterAsync(email)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(4);
    }

    [Fact]
    public async Task Register_WithInvalidInput_ReturnsBadRequest()
    {
        var response = await _api.RegisterAsync(AccountsApi.UniqueEmail(), password: "short");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        problem!.Extensions["code"]!.ToString().ShouldBe("accounts.invalid_password");
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_ReturnsTokens()
    {
        var email = AccountsApi.UniqueEmail();
        await _api.RegisterAsync(email);

        var response = await _api.LoginAsync(email, AccountsApi.DefaultPassword);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("wrong password")]
    [InlineData(null)]
    public async Task Login_WithWrongPasswordOrUnknownEmail_ReturnsTheSameUnauthorizedError(string? password)
    {
        var email = AccountsApi.UniqueEmail();
        await _api.RegisterAsync(email);

        var wrongPassword = await _api.LoginAsync(email, password!);
        var unknownEmail = await _api.LoginAsync(AccountsApi.UniqueEmail(), AccountsApi.DefaultPassword);

        wrongPassword.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        unknownEmail.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await wrongPassword.Content.ReadAsStringAsync(Ct)).ShouldContain("auth.invalid_credentials");
        (await unknownEmail.Content.ReadAsStringAsync(Ct)).ShouldContain("auth.invalid_credentials");
    }

    [Fact]
    public async Task ProtectedEndpoint_WithoutToken_ReturnsUnauthorized()
    {
        (await _api.GetMeAsync(accessToken: null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithTamperedToken_ReturnsUnauthorized()
    {
        var tokens = await _api.RegisterNewPlayerAsync();
        var tampered = tokens.AccessToken[..^4] + (tokens.AccessToken.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");

        (await _api.GetMeAsync(tampered)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AccessToken_IsES256AndVerifiableWithThePublishedJwks()
    {
        var tokens = await _api.RegisterNewPlayerAsync();
        var jwksJson = await factory.CreateClient().GetStringAsync(new Uri("/.well-known/jwks.json", UriKind.Relative), Ct);
        var jwks = new JsonWebKeySet(jwksJson);

        var validation = await new JsonWebTokenHandler().ValidateTokenAsync(tokens.AccessToken, new TokenValidationParameters
        {
            ValidIssuer = "liveforge",
            ValidAudience = "liveforge-game",
            IssuerSigningKeys = jwks.GetSigningKeys(),
        });

        validation.IsValid.ShouldBeTrue();
        var jwt = (JsonWebToken)validation.SecurityToken;
        jwt.Alg.ShouldBe(SecurityAlgorithms.EcdsaSha256);
        jwt.Subject.ShouldBe(tokens.PlayerId.ToString());
        jwks.Keys.ShouldHaveSingleItem().HasPrivateKey.ShouldBeFalse();
    }
}
