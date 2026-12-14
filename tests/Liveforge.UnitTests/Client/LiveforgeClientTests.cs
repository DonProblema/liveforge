using Liveforge.Client;
using static Liveforge.UnitTests.Client.FakeHttpTransport;

namespace Liveforge.UnitTests.Client;

public sealed class LiveforgeClientTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemorySessionStore _store = new();
    private readonly List<TimeSpan> _delays = [];
    private DateTimeOffset _now = Now;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private LiveforgeClient NewClient(FakeHttpTransport transport) => new(
        new LiveforgeClientOptions("http://api.test")
        {
            Clock = () => _now,
            Delay = (delay, _) =>
            {
                _delays.Add(delay);
                return Task.CompletedTask;
            },
        },
        transport,
        _store);

    private static Task<HttpResponse> Answer(HttpResponse response) => Task.FromResult(response);

    [Fact]
    public async Task SignIn_OnFirstLaunch_CreatesAGuest_AndKeepsItsCredentials()
    {
        var transport = new FakeHttpTransport((request, _) => Answer(Json(201, new { tokens = Tokens(Now), deviceSecret = "secret" })));
        var client = NewClient(transport);

        await client.SignInAsync(Ct);

        client.IsSignedIn.ShouldBeTrue();
        var body = transport.To("/api/v1/auth/guest").Single().Body!;
        body.ShouldContain("\"deviceId\":\"lf-");
        body.ShouldNotContain("deviceSecret");
        _store.Get("liveforge.device_id").ShouldStartWith("lf-");
        _store.Get("liveforge.device_secret").ShouldBe("secret");
        _store.Get("liveforge.refresh_token").ShouldBe("refresh-1");
    }

    [Fact]
    public async Task GuestCreation_IsNotRetried_AndStoresNothing_WhenTheAnswerIsLost()
    {
        // The server may have created the account; repeating the request with the same device id would then fail.
        var transport = new FakeHttpTransport((_, _) => throw new HttpRequestException("connection reset"));
        var client = NewClient(transport);

        var error = await Should.ThrowAsync<LiveforgeException>(() => client.SignInAsync(Ct));

        error.Status.ShouldBe(0);
        error.IsTransient.ShouldBeTrue();
        transport.Requests.Count.ShouldBe(1);
        _store.Get("liveforge.device_id").ShouldBeNull();
    }

    [Fact]
    public async Task SignIn_ResumesTheStoredSession_WithItsRefreshToken()
    {
        _store.Set("liveforge.refresh_token", "refresh-0");
        var transport = new FakeHttpTransport((_, _) => Answer(Json(200, Tokens(Now))));
        var client = NewClient(transport);

        await client.SignInAsync(Ct);

        transport.Requests.Single().Url.AbsolutePath.ShouldBe("/api/v1/auth/refresh");
        transport.Requests.Single().Body.ShouldBe("{\"refreshToken\":\"refresh-0\"}");
        _store.Get("liveforge.refresh_token").ShouldBe("refresh-1");
    }

    [Fact]
    public async Task SignIn_FallsBackToTheGuestCredentials_WhenTheRefreshTokenIsRejected()
    {
        _store.Set("liveforge.refresh_token", "revoked");
        _store.Set("liveforge.device_id", "lf-device");
        _store.Set("liveforge.device_secret", "secret");
        var transport = new FakeHttpTransport((request, _) => Answer(request.Url.AbsolutePath switch
        {
            "/api/v1/auth/refresh" => Problem(401, "auth.invalid_refresh_token"),
            _ => Json(200, new { tokens = Tokens(Now, "2") }),
        }));
        var client = NewClient(transport);

        await client.SignInAsync(Ct);

        transport.To("/api/v1/auth/guest").Single().Body.ShouldBe("{\"deviceId\":\"lf-device\",\"deviceSecret\":\"secret\"}");
        client.IsSignedIn.ShouldBeTrue();
    }

    [Fact]
    public async Task RejectedGuestCredentials_AreReported_NotReplacedByANewAccount()
    {
        _store.Set("liveforge.device_id", "lf-device");
        _store.Set("liveforge.device_secret", "wrong");
        var transport = new FakeHttpTransport((_, _) => Answer(Problem(401, "accounts.invalid_device_credentials")));
        var client = NewClient(transport);

        var error = await Should.ThrowAsync<LiveforgeException>(() => client.SignInAsync(Ct));

        error.Code.ShouldBe("client.guest_credentials_rejected");
        transport.To("/api/v1/auth/guest").Count().ShouldBe(1);
    }

    [Fact]
    public async Task AnAccessTokenAboutToExpire_IsRefreshedBeforeTheCall()
    {
        var transport = new FakeHttpTransport((request, _) => Answer(request.Url.AbsolutePath switch
        {
            "/api/v1/auth/login" => Json(200, Tokens(Now)),
            "/api/v1/auth/refresh" => Json(200, Tokens(Now.AddMinutes(15), "2")),
            _ => Json(200, new { id = Guid.NewGuid(), displayName = "Runner" }),
        }));
        var client = NewClient(transport);
        await client.LoginAsync("a@b.c", "password", Ct);

        _now = Now.AddMinutes(14).AddSeconds(30);
        await client.Players.GetMeAsync(Ct);

        transport.To("/api/v1/auth/refresh").Count().ShouldBe(1);
        transport.To("/api/v1/players/me").Single().Headers["Authorization"].ShouldBe("Bearer access-2");
    }

    [Fact]
    public async Task ConcurrentCalls_ShareOneRefresh()
    {
        // Refresh tokens rotate and reuse revokes the session: two refreshes in parallel would sign the player out.
        var refreshGate = new TaskCompletionSource();
        var transport = new FakeHttpTransport(async (request, _) =>
        {
            switch (request.Url.AbsolutePath)
            {
                case "/api/v1/auth/login":
                    return Json(200, Tokens(Now));
                case "/api/v1/auth/refresh":
                    await refreshGate.Task;
                    return Json(200, Tokens(Now.AddMinutes(15), "2"));
                default:
                    return Json(200, new List<object>());
            }
        });
        var client = NewClient(transport);
        await client.LoginAsync("a@b.c", "password", Ct);
        _now = Now.AddMinutes(15);

        var calls = Enumerable.Range(0, 5).Select(_ => client.Economy.GetWalletAsync(Ct)).ToList();
        refreshGate.SetResult();
        await Task.WhenAll(calls);

        transport.To("/api/v1/auth/refresh").Count().ShouldBe(1);
        transport.To("/api/v1/players/me/wallet").ShouldAllBe(r => r.Headers["Authorization"] == "Bearer access-2");
    }

    [Fact]
    public async Task A401_RefreshesOnce_AndRepeatsTheCall()
    {
        var transport = new FakeHttpTransport((request, count) => Answer(request.Url.AbsolutePath switch
        {
            "/api/v1/auth/login" => Json(200, Tokens(Now)),
            "/api/v1/auth/refresh" => Json(200, Tokens(Now, "2")),
            _ when count == 1 => Problem(401, "auth.unauthorized"),
            _ => Json(200, new List<object>()),
        }));
        var client = NewClient(transport);
        await client.LoginAsync("a@b.c", "password", Ct);

        await client.Economy.GetInventoryAsync(Ct);

        transport.To("/api/v1/players/me/inventory").Select(r => r.Headers["Authorization"])
            .ShouldBe(["Bearer access-1", "Bearer access-2"]);
    }

    [Fact]
    public async Task ASessionThatCannotBeRenewed_SignsThePlayerOut()
    {
        var signedIn = new List<bool>();
        var transport = new FakeHttpTransport((request, _) => Answer(request.Url.AbsolutePath switch
        {
            "/api/v1/auth/login" => Json(200, Tokens(Now)),
            _ => Problem(401, "auth.unauthorized"),
        }));
        var client = NewClient(transport);
        client.SessionChanged += signedIn.Add;
        await client.LoginAsync("a@b.c", "password", Ct);

        var error = await Should.ThrowAsync<LiveforgeException>(() => client.Players.GetMeAsync(Ct));

        error.Code.ShouldBe("client.session_expired");
        client.IsSignedIn.ShouldBeFalse();
        signedIn.ShouldBe([true, false]);
        _store.Get("liveforge.refresh_token").ShouldBeNull();
    }

    [Fact]
    public async Task SafeCalls_AreRetriedOnTransientErrors_HonouringRetryAfter()
    {
        var transport = new FakeHttpTransport((_, count) => Answer(count switch
        {
            1 => Problem(503, "leaderboards.unavailable"),
            2 => Problem(429, "rate_limited", new Dictionary<string, string> { ["Retry-After"] = "7" }),
            _ => Json(200, new List<object>()),
        }));
        var client = NewClient(transport);

        await client.Leaderboards.ListAsync(Ct);

        transport.Requests.Count.ShouldBe(3);
        _delays.ShouldBe([TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(7)]);
    }

    [Fact]
    public async Task SafeCalls_GiveUpAfterTwoRetries_WithTheServersErrorCode()
    {
        var transport = new FakeHttpTransport((_, _) => Answer(Problem(503, "leaderboards.unavailable")));
        var client = NewClient(transport);

        var error = await Should.ThrowAsync<LiveforgeException>(() => client.Leaderboards.GetTopAsync("endless", cancellationToken: Ct));

        error.Status.ShouldBe(503);
        error.Code.ShouldBe("leaderboards.unavailable");
        transport.Requests.Count.ShouldBe(1 + ApiConnection.MaxRetries);
    }

    [Fact]
    public async Task StartingAMatch_IsNotRetried()
    {
        var transport = new FakeHttpTransport((request, _) => Answer(request.Url.AbsolutePath == "/api/v1/auth/login"
            ? Json(200, Tokens(Now))
            : Problem(503, "unavailable")));
        var client = NewClient(transport);
        await client.LoginAsync("a@b.c", "password", Ct);

        await Should.ThrowAsync<LiveforgeException>(() => client.Matches.StartAsync("endless", Ct));

        transport.To("/api/v1/matches").Count().ShouldBe(1);
    }

    [Fact]
    public async Task APurchase_KeepsItsIdempotencyKeyAcrossRetries_AndReportsAReplay()
    {
        var receipt = new { purchaseId = Guid.NewGuid(), sku = "skin.red", currency = "Coins", price = 100, balanceAfter = 400 };
        var transport = new FakeHttpTransport((request, count) => Answer(request.Url.AbsolutePath switch
        {
            "/api/v1/auth/login" => Json(200, Tokens(Now)),
            _ when count == 1 => Problem(502, "bad_gateway"),
            _ => Json(201, receipt, new Dictionary<string, string> { ["Idempotent-Replayed"] = "true" }),
        }));
        var client = NewClient(transport);
        await client.LoginAsync("a@b.c", "password", Ct);

        var result = await client.Economy.PurchaseAsync("skin.red", cancellationToken: Ct);

        var keys = transport.To("/api/v1/store/purchases").Select(r => r.Headers["Idempotency-Key"]).ToList();
        keys.Count.ShouldBe(2);
        keys.Distinct().Count().ShouldBe(1);
        result.IsReplay.ShouldBeTrue();
        result.Currency.ShouldBe(Currency.Coins);
    }

    [Fact]
    public async Task SubmittingAResult_SignsItWithTheMatchKey()
    {
        var ticket = new MatchTicket { MatchId = Guid.NewGuid(), SigningKey = Base64Url.Encode(new byte[32]), Leaderboard = "endless" };
        var transport = new FakeHttpTransport((request, _) => Answer(request.Url.AbsolutePath == "/api/v1/auth/login"
            ? Json(200, Tokens(Now))
            : Json(200, new { matchId = ticket.MatchId, score = 1234, isPersonalBest = true, rank = 3 })));
        var client = NewClient(transport);
        await client.LoginAsync("a@b.c", "password", Ct);

        var result = await client.Matches.SubmitAsync(ticket, 1234, Ct);

        var request = transport.Requests[^1];
        request.Url.AbsolutePath.ShouldBe($"/api/v1/matches/{ticket.MatchId:D}/result");
        request.Body.ShouldBe($"{{\"score\":1234,\"signature\":\"{MatchSignature.Compute(ticket.SigningKey, ticket.MatchId, 1234)}\"}}");
        result.Rank.ShouldBe(3);
    }

    [Fact]
    public async Task AnErrorPageThatIsNotJson_StillBecomesALiveforgeException()
    {
        var transport = new FakeHttpTransport((_, _) => Answer(new HttpResponse(404, "<html>Not found</html>")));
        var client = NewClient(transport);

        var error = await Should.ThrowAsync<LiveforgeException>(() => client.Economy.GetOffersAsync(Ct));

        error.Status.ShouldBe(404);
        error.Code.ShouldBe("http.404");
    }

    [Fact]
    public async Task SignOut_WorksOffline_AndCanForgetTheDevice()
    {
        var transport = new FakeHttpTransport((request, _) => request.Url.AbsolutePath == "/api/v1/auth/guest"
            ? Answer(Json(201, new { tokens = Tokens(Now), deviceSecret = "secret" }))
            : throw new HttpRequestException("offline"));
        var client = NewClient(transport);
        await client.SignInAsGuestAsync(Ct);

        await client.SignOutAsync(forgetDevice: true, Ct);

        client.IsSignedIn.ShouldBeFalse();
        client.HasGuestCredentials.ShouldBeFalse();
        _store.Get("liveforge.device_id").ShouldBeNull();
    }
}
