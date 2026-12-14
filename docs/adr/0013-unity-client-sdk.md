# 0013. Unity client SDK: one C# core, tested in .NET, with pluggable platform seams

- **Status:** Accepted
- **Date:** 2026-12-14

## Context

A backend is only as good as the client code games write against it, and most of what goes wrong in production
goes wrong there:

- **Sessions:** refresh tokens rotate, and reusing one revokes the session ([ADR-0004](0004-authentication-and-sessions.md)).
  Two requests that both see an expired token and both refresh sign the player out.
- **Retries:** retrying everything can create a second guest account or a second match, and retrying nothing makes
  every network blip an error screen.
- **Guests:** the device secret is returned once ([ADR-0005](0005-guest-accounts-with-device-secrets.md)). Losing
  it, or creating a new guest over a rejected one, silently loses the player's progress.
- **Unity WebGL** has no threads, no `HttpClient`, no `System.Net.WebSockets` and no `Task.Delay` timers. Microsoft's
  SignalR client depends on all of them.
- **No Unity in CI:** an SDK that can only be tested inside the editor is, in practice, not tested.

## Decision

**1. One core, two builds.** The SDK's logic lives in the Unity package (`Runtime/Core`) as plain C# 9 for .NET
Standard 2.1, without engine references. `clients/Liveforge.Client` compiles those same files as a .NET library, so
unit tests and integration tests against the real API and hubs run in CI. Unity compiles exactly the code that was
tested. The language limits that follow (no records, no file-scoped namespaces) are enforced by the build.

**2. Platform seams, not platform code.** HTTP (`IHttpTransport`), WebSockets (`IWebSocketConnection`), storage
(`ISessionStore`) and waiting (`LiveforgeClientOptions.Delay`) are injected. The Unity layer provides
`UnityWebRequest`, a browser WebSocket through a `.jslib` in WebGL builds, `PlayerPrefs`, and a frame-based wait in
unscaled time. Tests provide fakes or the in-memory test server.

**3. Awaits resume on the caller's context.** The SDK never uses `ConfigureAwait(false)`. In Unity every
continuation returns to the main thread through Unity's synchronization context. In WebGL there is no other thread,
and a continuation queued to the thread pool would never run. Events (`TopChanged`, `Reconnected`) are raised on the
context that created the connection, so handlers can touch GameObjects.

**4. Retries follow what is safe to repeat.** Reads, signed result submissions, purchases (same idempotency key on
every attempt) and reward claims are retried twice on network errors and 429/502/503/504, honouring `Retry-After`.
Starting a match is not retried: a lost answer would leave an orphan match against the rate limit. Neither is
creating a guest: if the answer is lost, that device id belongs to an account whose secret was never seen. The device
id is stored only together with its secret, and the next attempt uses a fresh one. Refreshing is never retried.

**5. One refresh at a time.** Tokens are renewed 60 s before they expire, and once more on a 401. A semaphore makes
concurrent callers wait for the refresh in progress instead of starting their own. If the refresh token is gone, a
guest signs back in with the device credentials. If the server rejects those, the SDK reports it
(`client.guest_credentials_rejected`) instead of creating a new account over the old one.

**6. A minimal SignalR client of our own.** About 500 lines speak the JSON hub protocol over the injected WebSocket:
handshake, invocations with results, server calls, ping every 15 s, a 30 s server timeout, reconnect with backoff and
a fresh token. The feeds watch the same leaderboards again after a reconnect and raise their events with current
values, so the UI catches up on what it missed. Only the WebSocket transport is supported: browsers and the API
both have it, and it keeps the client small.

**7. Old builds keep working.** Enum values the server adds later read as `Unknown` instead of failing
deserialization. Games cannot force every player to update.

**8. Distributed as a UPM package by git URL**, with deterministic `.meta` files kept in git. Unity ignores assets
without one, so CI checks that none is missing, and compiles the Unity-only code against API stubs, both as a
desktop and as a WebGL player.

The API gained configurable CORS (`Cors:AllowedOrigins`) in the same change: a WebGL build on itch.io or GitHub Pages
is another origin.

## Consequences

- The Unity layer (four small files and the `.jslib`) is compiled in CI but only runs in Unity. It is checked by
  importing the package into a real game: [Running Worker](https://github.com/DonProblema/running-worker).
- Our SignalR client must follow protocol changes by hand. The JSON hub protocol has been stable since ASP.NET Core
  2.1, and the integration tests run it against the real hubs on every build.
- The session lives in `PlayerPrefs`, unencrypted. A game that needs more implements `ISessionStore` over the
  platform keystore.
- Without `ConfigureAwait(false)`, JSON parsing runs on the main thread. Payloads are a few KB, so this costs well
  under a millisecond per call.
- Waits advance frame by frame: while the game is suspended (background tab, app in background), keep-alives stop,
  the server drops the connection after 30 s, and the feeds reconnect on resume.
