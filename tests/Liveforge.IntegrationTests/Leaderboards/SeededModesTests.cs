using System.Net.Http.Json;
using Liveforge.Application.Leaderboards;
using Liveforge.Domain.Leaderboards;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Matches;

namespace Liveforge.IntegrationTests.Leaderboards;

public sealed class SeededModesTests(LiveforgeApiFactory factory)
{
    /// <summary>
    /// The mode Running Worker plays. A short first run must count, and the board must not be empty every Monday.
    /// </summary>
    [Fact]
    public async Task EndlessRun_AcceptsAFirstTimersRun_AndResetsMonthly()
    {
        var client = factory.CreateClient();
        var guest = (await new AccountsApi(client).CreateGuestAsync()).Tokens;

        var match = await new MatchesApi(client, guest.AccessToken).StartMatchAsync("endless-run");
        var boards = await client.GetFromJsonAsync<List<LeaderboardSummary>>(
            "/api/v1/leaderboards", LeaderboardTestData.Json, TestContext.Current.CancellationToken);

        match.MinDurationSeconds.ShouldBe(5);
        boards!.Single(b => b.Key == "endless-run").ResetSchedule.ShouldBe(ResetSchedule.Monthly);
    }
}
