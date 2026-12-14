#nullable enable
using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Liveforge.Client
{
    /// <summary>
    /// Signs a match result the way the server checks it:
    /// <c>Base64Url(HMAC-SHA256(signingKey, "{matchId:N}:{score}"))</c>, no padding, invariant culture.
    /// The signature proves the result came from the client that started the match; it does not prove the score
    /// was earned. The server's plausibility checks (minimum duration, score ceiling) cover that.
    /// </summary>
    public static class MatchSignature
    {
        public static string Compute(string signingKey, Guid matchId, long score)
        {
            var key = Base64Url.Decode(signingKey);
            var payload = Encoding.UTF8.GetBytes(matchId.ToString("N") + ":" + score.ToString(CultureInfo.InvariantCulture));
            using (var hmac = new HMACSHA256(key))
            {
                return Base64Url.Encode(hmac.ComputeHash(payload));
            }
        }
    }

    /// <summary>URL-safe Base64 without padding (RFC 4648 §5).</summary>
    public static class Base64Url
    {
        public static string Encode(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static byte[] Decode(string value)
        {
            var base64 = value.Replace('-', '+').Replace('_', '/');
            switch (base64.Length % 4)
            {
                case 2: base64 += "=="; break;
                case 3: base64 += "="; break;
            }

            return Convert.FromBase64String(base64);
        }
    }
}
