using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Liveforge.Domain.Matches;

/// <summary>
/// HMAC-SHA256 over <c>"{matchId:N}:{score}"</c> with the match's signing key, URL-safe Base64 without padding.
/// It binds a score to one match and proves it was produced by a client that received the key. It does not prove
/// the client is unmodified: the key is on the player's device (see ADR-0007).
/// </summary>
public static class MatchSignature
{
    public const int KeyBytes = 32;

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeyBytes);

    public static string Compute(byte[] key, Guid matchId, long score)
    {
        var message = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{matchId:N}:{score}"));
        return Base64Url.EncodeToString(HMACSHA256.HashData(key, message));
    }

    /// <summary>Constant-time comparison, so response timing reveals nothing about the expected signature.</summary>
    public static bool IsValid(byte[] key, Guid matchId, long score, string? signature)
    {
        if (string.IsNullOrEmpty(signature))
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Compute(key, matchId, score));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(signature));
    }
}
