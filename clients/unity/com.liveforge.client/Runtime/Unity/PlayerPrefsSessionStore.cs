#nullable enable
using UnityEngine;

namespace Liveforge.Client.Unity
{
    /// <summary>
    /// Keeps the session in <see cref="PlayerPrefs"/> (IndexedDB in WebGL builds), saved at once so a crash or a
    /// closed browser tab does not lose a freshly created guest. PlayerPrefs are not encrypted: on a shared or rooted
    /// device the session can be copied. For stronger protection, implement <see cref="ISessionStore"/> over the
    /// platform keystore.
    /// </summary>
    public sealed class PlayerPrefsSessionStore : ISessionStore
    {
        public string? Get(string key) => PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;

        public void Set(string key, string value)
        {
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
        }

        public void Delete(string key)
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
        }
    }
}
