#nullable enable
using System.Collections.Generic;

namespace Liveforge.Client
{
    /// <summary>
    /// Where the SDK keeps what lets a player sign back in: the guest device id and secret, and the refresh token.
    /// In Unity, <c>PlayerPrefsSessionStore</c>. Treat it like a password store; on a shared device anyone with the
    /// files can resume the session.
    /// </summary>
    public interface ISessionStore
    {
        string? Get(string key);

        void Set(string key, string value);

        void Delete(string key);
    }

    public sealed class InMemorySessionStore : ISessionStore
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();

        public string? Get(string key) => _values.TryGetValue(key, out var value) ? value : null;

        public void Set(string key, string value) => _values[key] = value;

        public void Delete(string key) => _values.Remove(key);
    }
}
