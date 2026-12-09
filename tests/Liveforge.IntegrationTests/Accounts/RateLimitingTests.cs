using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Accounts;

public sealed class RateLimitingTests(LiveforgeApiFactory factory)
{
    [Fact]
    public async Task AuthEndpoints_BeyondTheLimit_Return429WithRetryAfter()
    {
        await using var limited = factory.WithWebHostBuilder(builder =>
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
}
