using System.Net;
using Liveforge.Application.Matchmaking;
using Liveforge.Domain.Matchmaking;
using Liveforge.Infrastructure.Persistence;
using Liveforge.IntegrationTests.Leaderboards;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Matchmaking;

public sealed class DuelTests(LiveforgeApiFactory factory)
{
    private readonly MatchmakingTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheBetterScoreWins_AndBothRatingsMove()
    {
        var (mode, ada, bo, duelId) = await MatchedAsync();
        await using var bosLobby = await bo.ListenAsync(factory);

        await ada.PlayAsync(duelId, 500);
        var meanwhile = await bo.GetDuelAsync(duelId);
        await bo.PlayAsync(duelId, 300);
        var adas = await ada.WaitForResultAsync(duelId);
        var bos = await bosLobby.NextSettledAsync();

        // While Bo could still play, Ada's score was a secret.
        (meanwhile.Status, meanwhile.Opponent.HasStarted, meanwhile.Opponent.Score).ShouldBe((DuelStatus.Open, true, null));

        (adas.You.Result, adas.You.Score, adas.You.RatingChange).ShouldBe((DuelResult.Win, 500, 20));
        (adas.Opponent.Result, adas.Opponent.Score, adas.Opponent.RatingChange).ShouldBe((DuelResult.Loss, 300, -20));
        (bos.DuelId, bos.Status, bos.You.Result).ShouldBe((duelId, DuelStatus.Settled, DuelResult.Loss));
        (await ada.GetRatingsAsync()).ShouldBe([new RatingView(mode, 1_020, true, 1, 0, 0)]);
        (await bo.GetRatingsAsync()).ShouldBe([new RatingView(mode, 980, true, 0, 1, 0)]);

        // The next search uses the new level.
        (await ada.FindAsync(mode)).Search!.Rating.ShouldBe(1_020);
    }

    [Fact]
    public async Task StartingManyTimesAtOnce_IsOneAttempt()
    {
        var (_, ada, _, duelId) = await MatchedAsync();

        var starts = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ada.StartAsync(duelId)));

        starts.Select(s => (s.MatchId, s.SigningKey)).Distinct().ShouldHaveSingleItem();
        await ada.SubmitAsync(starts[0], 100);
        var again = await ada.TryStartAsync(duelId);
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await MatchmakingApi.CodeOf(again)).ShouldBe("duels.already_played");
    }

    [Fact]
    public async Task ANoShow_LosesTheDuel()
    {
        var (_, ada, bo, duelId) = await MatchedAsync();
        await ada.PlayAsync(duelId, 1);

        await _data.ExpireStartAsync(duelId);

        (await MatchmakingApi.CodeOf(await bo.TryStartAsync(duelId))).ShouldBe("duels.start_expired");
        var result = await bo.WaitForResultAsync(duelId);
        (result.You.Result, result.You.Score, result.You.RatingChange).ShouldBe((DuelResult.Loss, null, -20));
    }

    [Fact]
    public async Task GivingUpHalfWay_GivesTheOpponentTheirResultAtOnce()
    {
        var (_, ada, bo, duelId) = await MatchedAsync();
        await using var bosLobby = await bo.ListenAsync(factory);
        await ada.StartAsync(duelId); // Would keep Bo waiting until it expires, minutes from now.
        await bo.PlayAsync(duelId, 1);

        (await ada.ForfeitAsync(duelId)).You.HasForfeited.ShouldBeTrue();

        var result = await bosLobby.NextSettledAsync();
        (result.You.Result, result.You.RatingChange).ShouldBe((DuelResult.Win, 20));
        (result.Opponent.HasForfeited, result.Opponent.Score, result.Opponent.RatingChange).ShouldBe((true, null, -20));
        (await ada.ForfeitAsync(duelId)).Status.ShouldBe(DuelStatus.Settled); // A retry is safe, even after the result.
    }

    [Fact]
    public async Task GivingUpBeforeStarting_FreesThePlayer_AndTheOpponentStillPlaysForTheWin()
    {
        var (mode, ada, bo, duelId) = await MatchedAsync();

        await ada.ForfeitAsync(duelId);

        (await MatchmakingApi.CodeOf(await ada.TryStartAsync(duelId))).ShouldBe("duels.forfeited");
        (await ada.FindAsync(mode)).Status.ShouldBe(TicketStatus.Searching);
        var meanwhile = await bo.GetDuelAsync(duelId);
        (meanwhile.Status, meanwhile.Opponent.HasForfeited).ShouldBe((DuelStatus.Open, true));
        await bo.PlayAsync(duelId, 1);
        (await bo.WaitForResultAsync(duelId)).You.Result.ShouldBe(DuelResult.Win);
    }

    [Fact]
    public async Task GivingUpAfterPostingAScore_OrInSomeoneElsesDuel_IsRefused()
    {
        var (_, ada, _, duelId) = await MatchedAsync();
        await ada.PlayAsync(duelId, 100);
        var stranger = await MatchmakingApi.NewPlayerAsync(factory);

        var late = await ada.TryForfeitAsync(duelId);

        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await MatchmakingApi.CodeOf(late)).ShouldBe("duels.nothing_to_forfeit");
        (await stranger.TryForfeitAsync(duelId)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StartingAndGivingUpAtTheSameMoment_AlwaysEndsForfeited()
    {
        var (_, ada, bo, duelId) = await MatchedAsync();

        var starts = Enumerable.Range(0, 5).Select(_ => ada.TryStartAsync(duelId));
        var forfeits = Enumerable.Range(0, 5).Select(_ => ada.TryForfeitAsync(duelId));
        var responses = await Task.WhenAll(starts.Concat(forfeits));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK || r.StatusCode == HttpStatusCode.Conflict);
        await bo.PlayAsync(duelId, 1);
        var result = await bo.WaitForResultAsync(duelId);
        (result.You.Result, result.Opponent.HasForfeited).ShouldBe((DuelResult.Win, true));
        (await ada.GetRatingsAsync()).Single().Rating.ShouldBe(980);
    }

    [Fact]
    public async Task WhenNobodyPlays_NoRatingMoves()
    {
        var (_, ada, bo, duelId) = await MatchedAsync();

        await _data.ExpireStartAsync(duelId);

        (await ada.WaitForResultAsync(duelId)).You.Result.ShouldBe(DuelResult.NoContest);
        (await ada.GetRatingsAsync()).ShouldBeEmpty();
        (await bo.GetRatingsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task APlayerWhoFinishedTheirPart_CanSearchAgainAtOnce()
    {
        var (mode, ada, _, duelId) = await MatchedAsync();
        await ada.PlayAsync(duelId, 100);

        (await ada.TryGetTicketAsync()).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ada.CancelAsync()).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var search = await ada.FindAsync(mode);

        search.Status.ShouldBe(TicketStatus.Searching);
    }

    [Fact]
    public async Task SettlingFromSeveralInstancesAtOnce_MovesEachRatingOnce()
    {
        var (_, ada, bo, duelId) = await MatchedAsync();
        await ada.PlayAsync(duelId, 2);
        await bo.PlayAsync(duelId, 1);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _data.RunAsync<SettleDuelsHandler, int>(handler => handler.HandleAsync(Ct))));

        await ada.WaitForResultAsync(duelId);
        (await ada.GetRatingsAsync()).Single().Rating.ShouldBe(1_020);
        (await bo.GetRatingsAsync()).Single().Rating.ShouldBe(980);
    }

    [Fact]
    public async Task ADuel_IsOnlyVisibleToItsPlayers()
    {
        var (_, _, _, duelId) = await MatchedAsync();
        var stranger = await MatchmakingApi.NewPlayerAsync(factory);

        (await stranger.TryGetDuelAsync(duelId)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.TryStartAsync(duelId)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WithRedisDown_NobodyCanQueue_ButDuelsAreStillPlayedAndSettled()
    {
        await using var noRedis = factory.WithSettings(builder => builder.UseSetting(
            "ConnectionStrings:redis", "localhost:1,abortConnect=false,connectTimeout=200,syncTimeout=200,asyncTimeout=200"));
        var data = new MatchmakingTestData(noRedis.Services);
        var mode = await data.CreateModeAsync();
        var (ada, bo) = (await MatchmakingApi.NewPlayerAsync(noRedis), await MatchmakingApi.NewPlayerAsync(noRedis));

        foreach (var response in new[] { await ada.TryFindAsync(mode), await ada.TryGetTicketAsync(), await ada.CancelAsync() })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await MatchmakingApi.CodeOf(response)).ShouldBe("matchmaking.unavailable");
        }

        // Paired just before Redis went down.
        var now = DateTimeOffset.UtcNow;
        var duel = Duel.Create(Guid.CreateVersion7(), await data.ModeIdAsync(mode), Waiting(ada), Waiting(bo), now, TimeSpan.FromMinutes(1));
        await data.RunAsync<LiveforgeDbContext, int>(db =>
        {
            db.Duels.Add(duel);
            return db.SaveChangesAsync(Ct);
        });
        (await ada.FindAsync(mode)).Duel!.DuelId.ShouldBe(duel.Id);
        await ada.PlayAsync(duel.Id, 1);
        await bo.PlayAsync(duel.Id, 2);

        (await bo.WaitForResultAsync(duel.Id)).You.Result.ShouldBe(DuelResult.Win);

        WaitingPlayer Waiting(MatchmakingApi player) => new(Guid.NewGuid(), player.PlayerId, Elo.InitialRating, now);
    }

    private async Task<(string Mode, MatchmakingApi Ada, MatchmakingApi Bo, Guid DuelId)> MatchedAsync()
    {
        var mode = await _data.CreateModeAsync();
        var (ada, bo) = (await MatchmakingApi.NewPlayerAsync(factory), await MatchmakingApi.NewPlayerAsync(factory));
        await ada.FindAsync(mode);
        await bo.FindAsync(mode);
        return (mode, ada, bo, (await ada.WaitForDuelAsync()).DuelId);
    }
}
