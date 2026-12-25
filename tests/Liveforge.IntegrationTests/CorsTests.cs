using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests;

/// <summary>Browser builds of a game (Unity WebGL) call the API from their own origin.</summary>
public sealed class CorsTests(LiveforgeApiFactory factory)
{
    private const string GameOrigin = "https://game.example.com";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Client(bool allowLocalhost = false)
    {
        var configured = factory.WithSettings(builder =>
        {
            builder.UseSetting("Cors:AllowedOrigins:0", GameOrigin + "/");
            builder.UseSetting("Cors:AllowLocalhost", allowLocalhost ? "true" : "false");
        });
        return configured.CreateClient();
    }

    private static HttpRequestMessage Preflight(string origin, string method, string headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/store/purchases");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", headers);
        return request;
    }

    [Fact]
    public async Task AConfiguredOrigin_MayCallWithTheSdksHeaders()
    {
        using var client = Client();

        var response = await client.SendAsync(Preflight(GameOrigin, "POST", "authorization,content-type,idempotency-key"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(GameOrigin);
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Fact]
    public async Task AConfiguredOrigin_MayCancelAMatchmakingSearch()
    {
        using var client = Client();

        var response = await client.SendAsync(Preflight(GameOrigin, "DELETE", "authorization"), Ct);

        response.Headers.GetValues("Access-Control-Allow-Methods").Single().ShouldContain("DELETE");
    }

    [Fact]
    public async Task Responses_ExposeTheHeadersTheSdkReads()
    {
        using var client = Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/store/offers");
        request.Headers.Add("Origin", GameOrigin);

        var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Access-Control-Allow-Origin").Single().ShouldBe(GameOrigin);
        response.Headers.GetValues("Access-Control-Expose-Headers").Single().Split(',')
            .ShouldBe(["Retry-After", "Idempotent-Replayed"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("https://evil.example.com", false)]
    [InlineData("http://localhost:52341", false)]
    [InlineData("http://localhost:52341", true)]
    public async Task OtherOrigins_AreRefused_ExceptLocalhostWhenAllowed(string origin, bool allowLocalhost)
    {
        using var client = Client(allowLocalhost);

        var response = await client.SendAsync(Preflight(origin, "POST", "authorization"), Ct);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBe(allowLocalhost);
    }
}
