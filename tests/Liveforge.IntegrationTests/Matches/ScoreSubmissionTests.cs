using System.Net;
using System.Net.Http.Json;
using Liveforge.Application.Leaderboards;
using Liveforge.Application.Matches;
using Liveforge.Domain.Leaderboards;
using Liveforge.IntegrationTests.Accounts;
using Liveforge.IntegrationTests.Leaderboards;

namespace Liveforge.IntegrationTests.Matches;

public sealed class ScoreSubmissionTests(LiveforgeApiFactory factory)
{
    // No minimum duration, so tests can submit right away; rate and range limits still apply.
    private static readonly ScoreRules QuickRules = ScoreRules.Create(
        0, 1_000_000, maxScorePerSecond: null, scoreIsRunTimeMilliseconds: false,
        minMatchDuration: TimeSpan.Zero, maxMatchDuration: TimeSpan.FromMinutes(10)).Value;

    private readonly LeaderboardTestData _data = new(factory.Services);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(MatchesApi Api, Guid PlayerId)> NewPlayerAsync()
    {
        var tokens = await new AccountsApi(factory.CreateClient()).RegisterNewPlayerAsync();
        return (new MatchesApi(factory.CreateClient(), tokens.AccessToken), tokens.PlayerId);
    }

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Dictionary<string, object>>(Ct))!["code"].ToString()!;

    [Fact]
    public async Task SignedResult_IsRecorded_AndShowsUpOnTheLeaderboard()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var (api, playerId) = await NewPlayerAsync();

        var startResponse = await api.StartAsync(key);
        startResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var match = (await startResponse.Content.ReadFromJsonAsync<MatchStarted>(LeaderboardTestData.Json, Ct))!;
        match.MinDurationSeconds.ShouldBe(0);

        var response = await api.SubmitAsync(match, 4_200);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<ScoreSubmitted>(LeaderboardTestData.Json, Ct))!;
        result.ShouldBe(new ScoreSubmitted(match.MatchId, key, 4_200, 1, IsPersonalBest: true, Rank: 1, BestScore: 4_200));

        var top = await factory.CreateClient().GetFromJsonAsync<LeaderboardPage>($"/api/v1/leaderboards/{key}", LeaderboardTestData.Json, Ct);
        top!.Entries.ShouldHaveSingleItem().PlayerId.ShouldBe(playerId);
    }

    [Fact]
    public async Task RetryingTheSameResult_ReturnsTheSameOutcome_ButADifferentResultIsAConflict()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var (api, _) = await NewPlayerAsync();
        var match = await api.StartMatchAsync(key);

        var first = await (await api.SubmitAsync(match, 300)).Content.ReadAsStringAsync(Ct);
        var retry = await api.SubmitAsync(match, 300);

        retry.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await retry.Content.ReadAsStringAsync(Ct)).ShouldBe(first);

        var different = await api.SubmitAsync(match, 301);
        different.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(different)).ShouldBe("matches.already_submitted");
    }

    [Fact]
    public async Task ConcurrentResultsForOneMatch_OnlyOneIsAccepted()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var (api, _) = await NewPlayerAsync();
        var match = await api.StartMatchAsync(key);

        var responses = await Task.WhenAll(Enumerable.Range(1, 10).Select(i => api.SubmitAsync(match, i * 100)));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(9);

        var accepted = await responses.Single(r => r.IsSuccessStatusCode).Content.ReadFromJsonAsync<ScoreSubmitted>(LeaderboardTestData.Json, Ct);
        var top = await factory.CreateClient().GetFromJsonAsync<LeaderboardPage>($"/api/v1/leaderboards/{key}", LeaderboardTestData.Json, Ct);
        top!.Entries.ShouldHaveSingleItem().Score.ShouldBe(accepted!.Score);
    }

    [Fact]
    public async Task TamperedScore_FailsTheSignatureCheck()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var (api, _) = await NewPlayerAsync();
        var match = await api.StartMatchAsync(key);

        var response = await api.SubmitAsync(match.MatchId, 999_999, MatchesApi.Sign(match, 100));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorCodeAsync(response)).ShouldBe("matches.invalid_signature");
    }

    [Fact]
    public async Task ResultSubmittedFasterThanTheModeAllows_IsRejected()
    {
        var (api, _) = await NewPlayerAsync();
        var match = await api.StartMatchAsync("endless-run"); // seeded: 15 s minimum

        var response = await api.SubmitAsync(match, 10);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorCodeAsync(response)).ShouldBe("matches.too_short");
        (await api.SubmitAsync(match, 10)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AnotherPlayersMatch_IsNotFound()
    {
        var key = await _data.CreateLeaderboardAsync(rules: QuickRules);
        var (owner, _) = await NewPlayerAsync();
        var (intruder, _) = await NewPlayerAsync();
        var match = await owner.StartMatchAsync(key);

        (await intruder.SubmitAsync(match, 100)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WithoutAToken_Returns401()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/v1/matches", new { leaderboard = "endless-run" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
