using Liveforge.Application.Matchmaking;
using Liveforge.Domain.Matchmaking;
using Microsoft.AspNetCore.Hosting;

namespace Liveforge.IntegrationTests.Matchmaking;

/// <summary>The matchmaking job rests while there is nothing to do. Here it would rest for an hour if nobody woke it.</summary>
public sealed class MatchmakingRestTests(LiveforgeApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AfterAQuietWhile_ANewSearch_IsPairedPlayedAndSettled()
    {
        await using var quiet = factory.WithSettings(builder => builder
            .UseSetting("Matchmaking:TickInterval", "00:00:00.100")
            .UseSetting("Matchmaking:IdleTickInterval", "01:00:00"));
        var mode = await new MatchmakingTestData(quiet.Services).CreateModeAsync();
        var (ada, bo) = (await MatchmakingApi.NewPlayerAsync(quiet), await MatchmakingApi.NewPlayerAsync(quiet));
        await Task.Delay(1_000, Ct); // Long enough for the job to find nothing and rest.

        await ada.FindAsync(mode);
        await bo.FindAsync(mode);

        var duel = await ada.WaitForDuelAsync();
        duel.Opponent.PlayerId.ShouldBe(bo.PlayerId);

        // It must stay awake for the whole duel: finishing one is not announced to it.
        await ada.PlayAsync(duel.DuelId, 100);
        await Task.Delay(1_000, Ct);
        await bo.PlayAsync(duel.DuelId, 200);

        (await ada.WaitForResultAsync(duel.DuelId)).You.Result.ShouldBe(DuelResult.Loss);
    }
}
