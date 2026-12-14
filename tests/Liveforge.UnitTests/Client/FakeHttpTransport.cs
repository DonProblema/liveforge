using System.Collections.Concurrent;
using Liveforge.Client;

namespace Liveforge.UnitTests.Client;

/// <summary>Answers requests with a scripted handler and records what was sent.</summary>
internal sealed class FakeHttpTransport(Func<HttpRequest, int, Task<HttpResponse>> respond) : IHttpTransport
{
    private readonly ConcurrentQueue<HttpRequest> _requests = new();

    public IReadOnlyList<HttpRequest> Requests => [.. _requests];

    public IEnumerable<HttpRequest> To(string path) => Requests.Where(r => r.Url.AbsolutePath == path);

    public Task<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        _requests.Enqueue(request);
        return respond(request, To(request.Url.AbsolutePath).Count());
    }

    public static HttpResponse Json(int status, object body, IDictionary<string, string>? headers = null) =>
        new(status, Liveforge.Client.Json.Serialize(body), headers);

    public static HttpResponse Problem(int status, string code, IDictionary<string, string>? headers = null) =>
        Json(status, new { title = "Problem", status, code }, headers);

    public static AuthTokens Tokens(DateTimeOffset now, string suffix = "1") => new()
    {
        PlayerId = Guid.Parse("0193c0de-0000-7000-8000-000000000001"),
        AccessToken = "access-" + suffix,
        AccessTokenExpiresAt = now.AddMinutes(15),
        RefreshToken = "refresh-" + suffix,
        RefreshTokenExpiresAt = now.AddDays(30),
    };
}
