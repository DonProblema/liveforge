using System.Threading.Channels;
using Liveforge.Domain.Leaderboards;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.AspNetCore.Mvc.Testing;
using Sdk = Liveforge.Client;
using SdkRealtime = Liveforge.Client.Realtime;

namespace Liveforge.IntegrationTests.ClientSdk;

/// <summary>
/// The C# client SDK (the core of the Unity package) against the real API and hubs: what a game does, end to end.
/// Only the transports differ from a game build: they reach the in-memory test server instead of the network.
/// </summary>
public sealed class ClientSdkTests(LiveforgeApiFactory factory)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    // No minimum duration, so a run can be submitted right away.
    private static readonly ScoreRules QuickRules = ScoreRules.Create(
        0, 1_000_000, maxScorePerSecond: null, scoreIsRunTimeMilliseconds: false,
        minMatchDuration: TimeSpan.Zero, maxMatchDuration: TimeSpan.FromMinutes(10)).Value;

    private readonly LeaderboardTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Sdk.LiveforgeClient NewClient(Sdk.ISessionStore? store = null)
    {
        var http = factory.CreateClient();
        return new Sdk.LiveforgeClient(
            new Sdk.LiveforgeClientOptions(http.BaseAddress!.ToString()), new Sdk.HttpClientTransport(http), store ?? new Sdk.InMemorySessionStore());
    }

    private Func<SdkRealtime.IWebSocketConnection> Sockets() =>
        () => new SdkRealtime.ClientWebSocketConnection((url, cancellationToken) => factory.Server.CreateWebSocketClient().ConnectAsync(url, cancellationToken));

    [Fact]
    public async Task AGuestPlaysARun_AndLandsOnTheLeaderboard()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var client = NewClient();
        await client.SignInAsync(Ct);
        await client.Players.UpdateMeAsync("Sdk Runner", null, Ct);

        var ticket = await client.Matches.StartAsync(key, Ct);
        var result = await client.Matches.SubmitAsync(ticket, 4200, Ct);
        var retried = await client.Matches.SubmitAsync(ticket, 4200, Ct);

        result.IsPersonalBest.ShouldBeTrue();
        result.Rank.ShouldBe(1);
        retried.Score.ShouldBe(4200);
        var top = await client.Leaderboards.GetTopAsync(key, 10, cancellationToken: Ct);
        top.Entries.Single().DisplayName.ShouldBe("Sdk Runner");
        var standing = await client.Leaderboards.GetMyStandingAsync(key, cancellationToken: Ct);
        standing.Player.Rank.ShouldBe(1);
        standing.Player.Score.ShouldBe(4200);
    }

    [Fact]
    public async Task ATamperedScore_IsRejected_WithItsErrorCode()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var client = NewClient();
        await client.SignInAsync(Ct);
        var ticket = await client.Matches.StartAsync(key, Ct);
        ticket.SigningKey = Sdk.Base64Url.Encode(new byte[32]); // Not the match's key.

        var error = await Should.ThrowAsync<Sdk.LiveforgeException>(() => client.Matches.SubmitAsync(ticket, 10, Ct));

        error.Status.ShouldBe(422);
        error.Code.ShouldStartWith("matches.");
    }

    [Fact]
    public async Task TheEconomy_ChargesOncePerIdempotencyKey_AndPaysTheDailyReward()
    {
        var client = NewClient();
        await client.SignInAsync(Ct);
        var opening = (await client.Economy.GetWalletAsync(Ct)).Single();

        var offers = await client.Economy.GetOffersAsync(Ct);
        var pack = offers.Single(o => o.Sku == "revive-pack-3");
        var key = Guid.NewGuid().ToString("N");
        var bought = await client.Economy.PurchaseAsync(pack.Sku, key, Ct);
        var replayed = await client.Economy.PurchaseAsync(pack.Sku, key, Ct);
        var daily = await client.Rewards.ClaimDailyAsync(Ct);

        bought.IsReplay.ShouldBeFalse();
        replayed.IsReplay.ShouldBeTrue();
        replayed.PurchaseId.ShouldBe(bought.PurchaseId);
        bought.BalanceAfter.ShouldBe(opening.Balance - pack.Price);
        daily.Reward.ClaimedNow.ShouldBeTrue();
        (await client.Economy.GetWalletAsync(Ct)).Single().Balance.ShouldBe(bought.BalanceAfter + daily.Reward.Amount);
        (await client.Economy.GetInventoryAsync(Ct)).Single(i => i.ItemKey == "revive-token").Quantity.ShouldBe(3);
        var ledger = await client.Economy.GetLedgerAsync(cancellationToken: Ct);
        ledger.Entries.Select(e => e.Reason).ShouldBe([Sdk.LedgerReason.Grant, Sdk.LedgerReason.Purchase, Sdk.LedgerReason.WelcomeGrant]);
        (await client.Rewards.GetDailyStatusAsync(Ct)).ClaimedToday.ShouldBeTrue();
    }

    [Fact]
    public async Task TheNextLaunch_ResumesTheSameAccount()
    {
        var store = new Sdk.InMemorySessionStore();
        var first = NewClient(store);
        await first.SignInAsync(Ct);

        var second = NewClient(store);
        await second.SignInAsync(Ct);

        second.PlayerId.ShouldBe(first.PlayerId);
        (await second.Players.GetMeAsync(Ct)).Id.ShouldBe(first.PlayerId!.Value);
    }

    [Fact]
    public async Task AGuestWhoseSessionWasRevoked_SignsBackInWithTheDevice()
    {
        var store = new Sdk.InMemorySessionStore();
        var first = NewClient(store);
        await first.SignInAsync(Ct);
        var playerId = first.PlayerId;
        await first.SignOutAsync(cancellationToken: Ct); // Revokes the refresh token on the server; keeps the device.

        var next = NewClient(store);
        await next.SignInAsync(Ct);

        next.PlayerId.ShouldBe(playerId);
    }

    [Fact]
    public async Task ALinkedGuest_CanSignInWithEmail_OnAnotherDevice()
    {
        var guest = NewClient();
        await guest.SignInAsync(Ct);
        var email = $"sdk-{Guid.NewGuid():N}@example.com";
        var profile = await guest.LinkAccountAsync(email, "correct horse battery staple", Ct);

        var otherDevice = NewClient();
        await otherDevice.LoginAsync(email, "correct horse battery staple", Ct);

        profile.IsGuest.ShouldBeFalse();
        otherDevice.PlayerId.ShouldBe(guest.PlayerId);
    }

    [Fact]
    public async Task TheLeaderboardFeed_PushesTheTop_AndTellsAPlayerTheyWereOvertaken()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var ana = NewClient();
        await ana.SignInAsync(Ct);
        var ben = NewClient();
        await ben.SignInAsync(Ct);
        var anaTicket = await ana.Matches.StartAsync(key, Ct);
        await ana.Matches.SubmitAsync(anaTicket, 500, Ct);

        using var feed = new SdkRealtime.LeaderboardFeed(ana, Sockets());
        var tops = Channel.CreateUnbounded<Sdk.LeaderboardPage>();
        var overtaken = Channel.CreateUnbounded<Sdk.OvertakenNotification>();
        feed.TopChanged += page => tops.Writer.TryWrite(page);
        feed.Overtaken += notification => overtaken.Writer.TryWrite(notification);
        await feed.StartAsync(Ct);
        var snapshot = await feed.WatchAsync(key, Ct);

        var benTicket = await ben.Matches.StartAsync(key, Ct);
        await ben.Matches.SubmitAsync(benTicket, 900, Ct);

        snapshot.Entries.Single().PlayerId.ShouldBe(ana.PlayerId!.Value);
        var pushed = await tops.Reader.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
        pushed.Entries.Select(e => e.Score).ShouldBe([900L, 500L]);
        var notification = await overtaken.Reader.ReadAsync(Ct).AsTask().WaitAsync(Wait, Ct);
        notification.YourRank.ShouldBe(2);
        notification.By.PlayerId.ShouldBe(ben.PlayerId!.Value);
        await feed.StopAsync();
    }

    [Fact]
    public async Task TheLobbyFeed_CountsThePlayerAsOnline()
    {
        var client = NewClient();
        await client.SignInAsync(Ct);
        using var lobby = new SdkRealtime.LobbyFeed(client, Sockets());

        var view = await lobby.StartAsync(100, Ct);
        var presence = await client.Presence.GetAsync([client.PlayerId!.Value], Ct);

        view.OnlineCount.ShouldBeGreaterThanOrEqualTo(1);
        presence.Single().IsOnline.ShouldBeTrue();
        await lobby.StopAsync();
    }

    [Fact]
    public async Task AHubCallError_CarriesTheServersCode()
    {
        var client = NewClient();
        await client.SignInAsync(Ct);
        using var feed = new SdkRealtime.LeaderboardFeed(client, Sockets());
        await feed.StartAsync(Ct);

        var error = await Should.ThrowAsync<SdkRealtime.HubException>(() => feed.WatchAsync("no such board!", Ct));

        error.Code.ShouldBe("leaderboards.invalid_key");
    }
}
