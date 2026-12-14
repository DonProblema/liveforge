#nullable enable
using System;

namespace Liveforge.Client
{
    /// <summary>
    /// The API refused a request. <see cref="Code"/> is the stable error code from the problem details
    /// (e.g. <c>matches.too_short</c>, <c>economy.insufficient_funds</c>): switch on it, not on the message.
    /// </summary>
    public sealed class LiveforgeException : Exception
    {
        public LiveforgeException(int status, string code, string message, TimeSpan? retryAfter = null)
            : base(message)
        {
            Status = status;
            Code = code;
            RetryAfter = retryAfter;
        }

        /// <summary>HTTP status, or 0 if the server could not be reached.</summary>
        public int Status { get; }

        public string Code { get; }

        /// <summary>Set on 429 (too many requests): when to try again.</summary>
        public TimeSpan? RetryAfter { get; }

        public bool IsUnauthorized => Status == 401;

        public bool IsRateLimited => Status == 429;

        /// <summary>Worth retrying later: the server was unreachable, overloaded or briefly unavailable.</summary>
        public bool IsTransient => Status == 0 || Status == 429 || Status == 502 || Status == 503 || Status == 504;

        public const string NetworkErrorCode = "client.network_error";
    }
}
