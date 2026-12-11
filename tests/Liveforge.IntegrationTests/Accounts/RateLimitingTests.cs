using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class RateLimitingTests(LiveforgeApiFactory factory)
{
    [Fact]
    public async Task AuthEndpoints_BeyondTheLimit_Return429WithRetryAfter()
    {
        await using var limited = factory.WithSettings(builder =>
            builder.UseSetting("RateLimiting:Auth:PermitLimit", "3"));
        var api = new AccountsApi(limited.CreateClient());

        var responses = new List<HttpResponseMessage>();
        for (var i = 0; i < 4; i++)
        {
            responses.Add(await api.LoginAsync(AccountsApi.UniqueEmail(), "whatever password"));
        }

        responses.Take(3).ShouldAllBe(r => r.StatusCode == HttpStatusCode.Unauthorized);
        responses[3].StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        responses[3].Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task BehindAProxy_EachClientIpGetsItsOwnLimit()
    {
        await using var proxied = factory.WithSettings(builder => builder
            .UseSetting("RateLimiting:Auth:PermitLimit", "1")
            .UseSetting("ForwardedHeaders:Enabled", "true"));
        var client = proxied.CreateClient();

        var first = await LoginFromAsync(client, "203.0.113.10");
        var sameIpAgain = await LoginFromAsync(client, "203.0.113.10");
        var otherIp = await LoginFromAsync(client, "203.0.113.20");

        first.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        sameIpAgain.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        otherIp.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task BehindAProxy_OnlyTheHopTheProxyAddedCounts()
    {
        await using var proxied = factory.WithSettings(builder => builder
            .UseSetting("RateLimiting:Auth:PermitLimit", "1")
            .UseSetting("ForwardedHeaders:Enabled", "true"));
        var client = proxied.CreateClient();

        // A client prepends made-up addresses; the proxy appends the real one last.
        var first = await LoginFromAsync(client, "198.51.100.1, 203.0.113.30");
        var spoofed = await LoginFromAsync(client, "198.51.100.2, 203.0.113.30");

        first.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        spoofed.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task WithoutAProxy_ForwardedHeadersAreIgnored()
    {
        await using var direct = factory.WithSettings(builder =>
            builder.UseSetting("RateLimiting:Auth:PermitLimit", "1"));
        var client = direct.CreateClient();

        var first = await LoginFromAsync(client, "203.0.113.40");
        var claimsAnotherIp = await LoginFromAsync(client, "203.0.113.50");

        first.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        claimsAnotherIp.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    private static async Task<HttpResponseMessage> LoginFromAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = AccountsApi.UniqueEmail(), password = "whatever password" }),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
