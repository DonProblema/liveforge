using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Liveforge.Application.Accounts;

/// <summary>Opaque, high-entropy secrets (refresh tokens, device secrets) and how they are stored.</summary>
public static class SecureTokens
{
    private const int TokenBytes = 32;

    /// <summary>256 random bits, URL-safe Base64.</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>
    /// SHA-256, hex. A fast hash is appropriate here (unlike for passwords): the input is 256 bits of randomness,
    /// so there is nothing to brute-force, and lookups by hash stay cheap.
    /// </summary>
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Compares a presented token with a stored hash in constant time.</summary>
    public static bool Matches(string token, string storedHash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(storedHash));
}
