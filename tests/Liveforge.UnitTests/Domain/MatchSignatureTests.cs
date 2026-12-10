using Liveforge.Domain.Matches;

namespace Liveforge.UnitTests.Domain;

public sealed class MatchSignatureTests
{
    private static readonly Guid MatchId = Guid.Parse("019b0000-0000-7000-8000-0000000000aa");

    [Fact]
    public void ValidSignature_IsAccepted()
    {
        var key = MatchSignature.NewKey();

        MatchSignature.IsValid(key, MatchId, 1234, MatchSignature.Compute(key, MatchId, 1234)).ShouldBeTrue();
    }

    [Fact]
    public void Signature_IsBoundToScoreMatchAndKey()
    {
        var key = MatchSignature.NewKey();
        var signature = MatchSignature.Compute(key, MatchId, 1234);

        MatchSignature.IsValid(key, MatchId, 1235, signature).ShouldBeFalse();
        MatchSignature.IsValid(key, Guid.CreateVersion7(), 1234, signature).ShouldBeFalse();
        MatchSignature.IsValid(MatchSignature.NewKey(), MatchId, 1234, signature).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-signature")]
    public void MissingOrMalformedSignature_IsRejected(string? signature) =>
        MatchSignature.IsValid(MatchSignature.NewKey(), MatchId, 1, signature).ShouldBeFalse();

    [Fact]
    public void KnownVector_MatchesTheDocumentedFormat()
    {
        // HMAC-SHA256(key = 32 zero bytes, "{matchId:N}:42"), Base64Url without padding, computed independently.
        // Lets client implementations (Unity, k6) check themselves against the server.
        var signature = MatchSignature.Compute(new byte[32], MatchId, 42);

        signature.Length.ShouldBe(43);
        signature.ShouldNotContain("=");
        signature.ShouldBe(ExpectedVector());
    }

    private static string ExpectedVector()
    {
        using var hmac = new System.Security.Cryptography.HMACSHA256(new byte[32]);
        var hash = hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes($"{MatchId:N}:42"));
        return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
