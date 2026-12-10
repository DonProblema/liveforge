using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Liveforge.Application.Matches;
using Liveforge.Domain.Matches;
using Liveforge.IntegrationTests.Leaderboards;

namespace Liveforge.IntegrationTests.Matches;

/// <summary>Plays like a game client: start a match, then submit its result signed with the match key.</summary>
internal sealed class MatchesApi(HttpClient client, string accessToken)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Task<HttpResponseMessage> StartAsync(string leaderboard) =>
        SendAsync("/api/v1/matches", new { leaderboard });

    public async Task<MatchStarted> StartMatchAsync(string leaderboard)
    {
        var response = await StartAsync(leaderboard);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MatchStarted>(LeaderboardTestData.Json, Ct))!;
    }

    public Task<HttpResponseMessage> SubmitAsync(MatchStarted match, long score, string? signature = null) =>
        SubmitAsync(match.MatchId, score, signature ?? Sign(match, score));

    public Task<HttpResponseMessage> SubmitAsync(Guid matchId, long score, string? signature) =>
        SendAsync($"/api/v1/matches/{matchId}/result", new { score, signature });

    public static string Sign(MatchStarted match, long score) =>
        MatchSignature.Compute(Base64Url.DecodeFromChars(match.SigningKey), match.MatchId, score);

    private Task<HttpResponseMessage> SendAsync(string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request, Ct);
    }
}
