using System.Net;
using System.Security.Cryptography;
using Liveforge.IntegrationTests.Accounts;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Matches;

public sealed class PlayerRateLimitTests(LiveforgeApiFactory factory)
{
    [Fact]
    public async Task StartingMatchesTooFast_Returns429PerPlayer_WithRetryAfter()
    {
        await using var limited = factory.WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:Players:StartMatch:Burst", "2")
            .UseSetting("RateLimiting:Players:StartMatch:PermitsPerMinute", "1"));
        var accounts = new AccountsApi(limited.CreateClient());
        var player = new MatchesApi(limited.CreateClient(), (await accounts.RegisterNewPlayerAsync()).AccessToken);
        var other = new MatchesApi(limited.CreateClient(), (await accounts.RegisterNewPlayerAsync()).AccessToken);

        (await player.StartAsync("endless-run")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await player.StartAsync("endless-run")).StatusCode.ShouldBe(HttpStatusCode.Created);
        var limitedResponse = await player.StartAsync("endless-run");

        limitedResponse.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limitedResponse.Headers.RetryAfter!.Delta!.Value.TotalSeconds.ShouldBeInRange(1, 60);
        (await other.StartAsync("endless-run")).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task TheLimitIsSharedByEveryInstance()
    {
        // Two hosts = two API instances with their own memory, sharing Redis and (as in production) the token
        // signing key, so a token from one instance is valid on the other.
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signingKeyPem = signingKey.ExportPkcs8PrivateKeyPem();
        await using var instanceA = factory.WithWebHostBuilder(Limit);
        await using var instanceB = factory.WithWebHostBuilder(Limit);
        var token = (await new AccountsApi(instanceA.CreateClient()).RegisterNewPlayerAsync()).AccessToken;

        (await new MatchesApi(instanceA.CreateClient(), token).StartAsync("endless-run")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await new MatchesApi(instanceB.CreateClient(), token).StartAsync("endless-run")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        void Limit(IWebHostBuilder builder) => builder
            .UseSetting("Auth:Jwt:SigningKeyPem", signingKeyPem)
            .UseSetting("RateLimiting:Players:StartMatch:Burst", "1")
            .UseSetting("RateLimiting:Players:StartMatch:PermitsPerMinute", "1");
    }
}
