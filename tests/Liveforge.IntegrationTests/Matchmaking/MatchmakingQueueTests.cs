using System.Net;
using System.Security.Cryptography;
using Liveforge.Application.Abstractions.Matchmaking;
using Liveforge.Application.Matchmaking;
using Liveforge.Domain.Matchmaking;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Matchmaking;

public sealed class MatchmakingQueueTests(LiveforgeApiFactory factory)
{
    private readonly MatchmakingTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoPlayersOfSimilarLevel_AreMatched_AndToldLive()
    {
        var mode = await _data.CreateModeAsync();
        var (ada, bo) = (await PlayerAsync(), await PlayerAsync());
        await using var adasLobby = await ada.ListenAsync(factory);

        var search = await ada.FindAsync(mode);
        search.Status.ShouldBe(TicketStatus.Searching);
        search.Search!.Rating.ShouldBe(Elo.InitialRating);
        await bo.FindAsync(mode);

        var pushed = await adasLobby.NextFoundAsync();
        var polled = await bo.WaitForDuelAsync();

        pushed.DuelId.ShouldBe(polled.DuelId);
        pushed.Status.ShouldBe(DuelStatus.Open);
        (pushed.You.PlayerId, pushed.Opponent.PlayerId).ShouldBe((ada.PlayerId, bo.PlayerId));
        (polled.You.PlayerId, polled.Opponent.PlayerId).ShouldBe((bo.PlayerId, ada.PlayerId));
        polled.Opponent.DisplayName.ShouldNotBeNullOrWhiteSpace();
        polled.Leaderboard.ShouldBe(mode);
    }

    [Fact]
    public async Task WithNobodyCloseInLevel_PlayersKeepWaiting_UntilSomeoneSuitableArrives()
    {
        var mode = await _data.CreateModeAsync();
        var (novice, expert, peer) = (await PlayerAsync(), await PlayerAsync(), await PlayerAsync());
        await _data.SetRatingAsync(mode, expert.PlayerId, 1_800);
        await _data.SetRatingAsync(mode, peer.PlayerId, 1_790);
        await novice.FindAsync(mode);
        await expert.FindAsync(mode);

        await Task.Delay(1_500, Ct); // Several rounds.
        (await novice.GetTicketAsync()).Status.ShouldBe(TicketStatus.Searching);
        var waiting = await expert.GetTicketAsync();
        waiting.Status.ShouldBe(TicketStatus.Searching);
        waiting.Search!.RatingGap.ShouldBeGreaterThan(new MatchmakingOptions().InitialRatingGap);

        await peer.FindAsync(mode);

        (await expert.WaitForDuelAsync()).Opponent.PlayerId.ShouldBe(peer.PlayerId);
        (await novice.GetTicketAsync()).Status.ShouldBe(TicketStatus.Searching);
    }

    [Fact]
    public async Task JoiningManyTimesAtOnce_IsOneSearch()
    {
        var mode = await _data.CreateModeAsync();
        var player = await PlayerAsync();

        var tickets = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => player.FindAsync(mode)));

        tickets.Select(t => t.Search!.QueuedAt).Distinct().ShouldHaveSingleItem();
        (await _data.Store.GetWaitingAsync(await _data.ModeIdAsync(mode), 100, Ct)).ShouldHaveSingleItem();
        await Task.Delay(1_000, Ct);
        (await _data.DuelsPerPlayerAsync(mode)).ShouldBeEmpty(); // Nobody is matched against themselves.
    }

    [Fact]
    public async Task SearchingInTwoModes_IsRefused_UntilTheFirstIsCancelled()
    {
        var (first, second) = (await _data.CreateModeAsync(), await _data.CreateModeAsync());
        var player = await PlayerAsync();
        await player.FindAsync(first);

        var refused = await player.TryFindAsync(second);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await MatchmakingApi.CodeOf(refused)).ShouldBe("matchmaking.already_queued");

        (await player.CancelAsync()).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await player.FindAsync(second)).Search!.Leaderboard.ShouldBe(second);
    }

    [Fact]
    public async Task APlayerWhoCancelled_IsNotMatched()
    {
        var mode = await _data.CreateModeAsync();
        var (gone, waiting) = (await PlayerAsync(), await PlayerAsync());
        await _data.SetRatingAsync(mode, gone.PlayerId, 1_000);
        await gone.FindAsync(mode);

        (await gone.CancelAsync()).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await gone.CancelAsync()).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await gone.TryGetTicketAsync()).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await waiting.FindAsync(mode);
        await Task.Delay(1_000, Ct);
        (await waiting.GetTicketAsync()).Status.ShouldBe(TicketStatus.Searching);
    }

    [Fact]
    public async Task OnceMatched_ItIsTooLateToCancel_AndJoiningAgainReturnsTheDuel()
    {
        var mode = await _data.CreateModeAsync();
        var (ada, bo) = (await PlayerAsync(), await PlayerAsync());
        await ada.FindAsync(mode);
        await bo.FindAsync(mode);
        var duel = await ada.WaitForDuelAsync();

        var cancelled = await ada.CancelAsync();
        cancelled.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await MatchmakingApi.CodeOf(cancelled)).ShouldBe("matchmaking.already_matched");
        (await ada.FindAsync(mode)).Duel!.DuelId.ShouldBe(duel.DuelId);
    }

    [Fact]
    public async Task IfRedisLosesItsData_MatchedPlayersStillFindTheirDuel()
    {
        var mode = await _data.CreateModeAsync();
        var (ada, bo) = (await PlayerAsync(), await PlayerAsync());
        await ada.FindAsync(mode);
        await bo.FindAsync(mode);
        var duel = await ada.WaitForDuelAsync();

        await _data.LoseTicketAsync(ada.PlayerId);

        (await ada.GetTicketAsync()).Duel!.DuelId.ShouldBe(duel.DuelId);
        (await ada.FindAsync(mode)).Duel!.DuelId.ShouldBe(duel.DuelId);
        (await ada.CancelAsync()).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task APlayerWhoDisappears_DropsOutOfTheQueue_WhilePollingKeepsOthersIn()
    {
        await using var impatient = factory.WithSettings(builder => builder.UseSetting("Matchmaking:TicketLease", "00:00:01"));
        var mode = await _data.CreateModeAsync();
        var (crashed, polling) = (await MatchmakingApi.NewPlayerAsync(impatient), await MatchmakingApi.NewPlayerAsync(impatient));

        // Too far apart to be matched with each other while both are in the queue.
        await _data.SetRatingAsync(mode, polling.PlayerId, 3_000);
        await crashed.FindAsync(mode);
        await polling.FindAsync(mode);
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(300, Ct);
            (await polling.GetTicketAsync()).Status.ShouldBe(TicketStatus.Searching);
        }

        (await crashed.TryGetTicketAsync()).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _data.Store.GetWaitingAsync(await _data.ModeIdAsync(mode), 10, Ct)).Select(p => p.PlayerId).ShouldBe([polling.PlayerId]);

        // Somebody at the crashed player's level is not matched with a ghost.
        var late = await PlayerAsync();
        await late.FindAsync(mode);
        await Task.Delay(1_000, Ct);
        (await late.GetTicketAsync()).Status.ShouldBe(TicketStatus.Searching);
    }

    [Fact]
    public async Task ManyPlayersOnSeveralInstances_AreEachMatchedExactlyOnce()
    {
        // The instances share the token signing key, as in production.
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = signingKey.ExportPkcs8PrivateKeyPem();
        await using var a = factory.WithSettings(builder => builder.UseSetting("Auth:Jwt:SigningKeyPem", pem));
        await using var b = factory.WithSettings(builder => builder.UseSetting("Auth:Jwt:SigningKeyPem", pem));
        var mode = await _data.CreateModeAsync();
        var players = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => MatchmakingApi.NewPlayerAsync(i % 2 == 0 ? a : b)));

        // On top of the timers, pair from both instances at once without the lock that normally keeps them apart.
        using var joined = new CancellationTokenSource();
        var pairing = Task.WhenAll(new[] { a, a, b, b }.Select(async instance =>
        {
            var data = new MatchmakingTestData(instance.Services);
            while (!joined.IsCancellationRequested)
            {
                await data.RunAsync<PairWaitingPlayersHandler, int>(handler => handler.HandleAsync(Ct));
            }
        }));
        await Task.WhenAll(players.Select(p => p.FindAsync(mode)));
        var duels = await Task.WhenAll(players.Select(p => p.WaitForDuelAsync()));
        await joined.CancelAsync();
        await pairing;

        var perPlayer = await _data.DuelsPerPlayerAsync(mode);
        perPlayer.Count.ShouldBe(40);
        perPlayer.Values.ShouldAllBe(count => count == 1);
        duels.CountBy(d => d.DuelId).ShouldAllBe(d => d.Value == 2);
    }

    [Fact]
    public async Task ACancelRacingWithThePairing_HasOneWinner()
    {
        var modeId = Guid.NewGuid();
        for (var i = 0; i < 50; i++)
        {
            var pair = new Pair(await QueueAsync(modeId), await QueueAsync(modeId));
            var duelId = Guid.NewGuid();

            var cancel = _data.Store.CancelAsync(pair.First.PlayerId, Ct);
            var claim = _data.Store.TryClaimAsync(modeId, pair, duelId, TimeSpan.FromSeconds(10), Ct);
            await Task.WhenAll(cancel, claim);

            // Either they left and nobody was paired, or they were paired and the cancel says so.
            (await cancel).ShouldBe((await claim) ? new CancelOutcome(false, duelId) : new CancelOutcome(true, null));

            // The other player is never lost: paired, or still waiting.
            (await _data.Store.RenewAsync(pair.Second.PlayerId, TimeSpan.FromSeconds(5), Ct))!.DuelId.ShouldBe((await claim) ? duelId : null);
            await _data.Store.CancelAsync(pair.Second.PlayerId, Ct);
        }
    }

    [Fact]
    public async Task AClaim_NeedsTheSameTickets_NotJustTheSamePlayers()
    {
        var modeId = Guid.NewGuid();
        var pair = new Pair(await QueueAsync(modeId), await QueueAsync(modeId));

        // The first player cancels and searches again: the plan was made for a search that no longer exists.
        await _data.Store.CancelAsync(pair.First.PlayerId, Ct);
        await QueueAsync(modeId, pair.First.PlayerId);

        (await _data.Store.TryClaimAsync(modeId, pair, Guid.NewGuid(), TimeSpan.FromSeconds(10), Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task IfADuelCannotBeSaved_ItsPlayersGoBackToTheQueue_KeepingTheirPlace()
    {
        var mode = await _data.CreateModeAsync();
        var player = await PlayerAsync();
        var search = (await player.FindAsync(mode)).Search!;

        // A player who does not exist in the database: saving any duel with them fails.
        await QueueAsync(await _data.ModeIdAsync(mode));
        await Task.Delay(1_000, Ct);

        var after = await player.GetTicketAsync();
        after.Status.ShouldBe(TicketStatus.Searching);
        after.Search!.QueuedAt.ShouldBe(search.QueuedAt);
        (await _data.DuelsPerPlayerAsync(mode)).ShouldBeEmpty();
    }

    [Fact]
    public async Task IfTheInstanceDiesBeforeSavingTheDuel_PlayersCanSearchAgain_OnceTheClaimLapses()
    {
        var mode = await _data.CreateModeAsync();
        var modeId = await _data.ModeIdAsync(mode);
        var player = await PlayerAsync();
        await _data.SetRatingAsync(mode, player.PlayerId, 5_000); // Out of reach of the ghost: only our claim pairs them.
        await player.FindAsync(mode);
        var ghost = await QueueAsync(modeId);
        var ticket = (await _data.Store.GetWaitingAsync(modeId, 10, Ct)).Single(p => p.PlayerId == player.PlayerId);
        (await _data.Store.TryClaimAsync(modeId, new Pair(ticket, ghost), Guid.NewGuid(), TimeSpan.FromSeconds(1), Ct)).ShouldBeTrue();

        // Claimed, but no duel yet: not matched, and not free to leave either.
        (await player.GetTicketAsync()).Status.ShouldBe(TicketStatus.Searching);
        (await player.CancelAsync()).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await Task.Delay(1_200, Ct);

        (await player.TryGetTicketAsync()).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await player.FindAsync(mode)).Status.ShouldBe(TicketStatus.Searching);
    }

    [Fact]
    public async Task UnknownModes_AndAnonymousCallers_AreRefused()
    {
        var player = await PlayerAsync();

        (await player.TryFindAsync("no-such-mode")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await player.TryFindAsync("Not A Key")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await factory.CreateClient().GetAsync("/api/v1/matchmaking/ticket", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private Task<MatchmakingApi> PlayerAsync() => MatchmakingApi.NewPlayerAsync(factory);

    /// <summary>Queues directly in the store, for players the API does not need to know.</summary>
    private async Task<WaitingPlayer> QueueAsync(Guid modeId, Guid? playerId = null)
    {
        var ticket = await _data.Store.EnqueueAsync(
            new QueueTicket(Guid.NewGuid(), playerId ?? Guid.NewGuid(), modeId, Elo.InitialRating, DateTimeOffset.UtcNow),
            TimeSpan.FromSeconds(5),
            Ct);
        return new WaitingPlayer(ticket.TicketId, ticket.PlayerId, ticket.Rating, ticket.QueuedAt);
    }
}
