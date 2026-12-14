# Liveforge Client for Unity

The Unity SDK for [Liveforge](https://github.com/DonProblema/liveforge): accounts, seasonal leaderboards,
server-validated scores, a virtual economy, rewards and live presence, from a few `await`s. Built for Unity 6
(6000.0+), on every platform including **WebGL**.

## Install

In **Window › Package Manager**, choose **+ › Install package from git URL…** and paste:

```
https://github.com/DonProblema/liveforge.git?path=clients/unity/com.liveforge.client
```

To pin a version, add `#<tag or commit>` at the end. Unity installs the one dependency,
`com.unity.nuget.newtonsoft-json`, by itself. The **Quick start** sample is under the package's **Samples** tab.

## Use

```csharp
using Liveforge.Client;
using Liveforge.Client.Unity;

var client = LiveforgeUnity.CreateClient("https://your-api.example.com");

// First launch: creates a guest account. Later launches: resumes the same account.
await client.SignInAsync(destroyCancellationToken);

// A run: start it when the player starts, submit when it ends. The result is signed with the match's key.
var match = await client.Matches.StartAsync("endless-run");
// ... play ...
var result = await client.Matches.SubmitAsync(match, score);
Debug.Log($"#{result.Rank}, personal best: {result.IsPersonalBest}");

var top = await client.Leaderboards.GetTopAsync("endless-run", top: 10);
var me = await client.Leaderboards.GetMyStandingAsync("endless-run", range: 2);
```

Create **one client** for the whole game (for example in a bootstrap scene kept with `DontDestroyOnLoad`) and call
it **from the main thread**. Awaits resume on the main thread, so it is safe to touch GameObjects after them.

### What the client does for you

- **Sessions.** Access tokens are renewed before they expire, and once more if the server rejects one. Requests
  made at the same time share one renewal. A guest whose session is gone signs back in with the device's
  credentials. `SessionChanged` tells you when the player is signed out for good.
- **Retries.** Requests that are safe to repeat are retried twice on network errors and on 429/502/503/504,
  honouring `Retry-After`. Starting a match and creating a guest are never repeated behind your back.
- **Purchases are charged once**, however many times a request is retried: `PurchaseAsync` sends an idempotency
  key, and `receipt.IsReplay` tells you when the server answered from an earlier attempt. To survive an app restart
  mid-purchase, store your own key until the call succeeds and pass it in.

### Accounts

| Call | What it does |
|---|---|
| `SignInAsync()` | Resume, else guest sign-in with this device, else create a guest. Call at startup. |
| `RegisterAsync(email, password, name)` / `LoginAsync(email, password)` | Email accounts. |
| `LinkAccountAsync(email, password)` | Adds an email to the current guest, keeping all progress. Offer it before the player changes devices: a guest lives on one device. |
| `SignOutAsync(forgetDevice)` | Ends the session. `forgetDevice: true` also forgets the guest; an unlinked guest is then lost. |

### Everything else

`client.Players` (profile), `client.Leaderboards`, `client.Matches`, `client.Economy` (offers, purchases, wallet,
ledger, inventory), `client.Rewards` (daily streak, pending prizes) and `client.Presence` (who is online).

### Live updates

```csharp
var leaderboards = LiveforgeUnity.CreateLeaderboardFeed(client);
leaderboards.TopChanged += page => scoreboard.Show(page.Entries);
leaderboards.Overtaken += n => toast.Show($"{n.By.DisplayName} passed you! You are now #{n.YourRank}");
await leaderboards.StartAsync();
var current = await leaderboards.WatchAsync("endless-run"); // the top now; TopChanged brings changes

var lobby = LiveforgeUnity.CreateLobbyFeed(client);
lobby.OnlineCountChanged += count => onlineLabel.text = $"{count} online";
var now = await lobby.StartAsync();

// In OnDestroy:
await leaderboards.StopAsync();
await lobby.StopAsync();
```

Events arrive on the main thread. If the connection drops, the feeds reconnect by themselves (with backoff), watch
the same leaderboards again and raise `TopChanged` / `OnlineCountChanged` with fresh values.
`feed.Connection.Reconnecting`, `Reconnected` and `Closed` let you show the state. A connected player counts as
online, so start the lobby feed only while the player is really in the game.

## Errors

Every failed call throws `LiveforgeException`. Switch on `Code`, the server's stable error code, not on the message:

```csharp
try { await client.Economy.PurchaseAsync("skin-neon-runner"); }
catch (LiveforgeException e) when (e.Code == "economy.insufficient_funds") { shop.ShowNotEnoughCoins(); }
catch (LiveforgeException e) when (e.Status == 0) { ShowOffline(); } // e.IsTransient: worth retrying later
```

Hub calls throw `Liveforge.Client.Realtime.HubException`, with the server's code in `Code`.

## WebGL

Works as is: HTTP goes through `UnityWebRequest` and realtime through the browser's WebSocket
(`Plugins/WebGL/LiveforgeWebSocket.jslib`). Two things to know:

- **CORS.** The API must allow the page's origin, e.g. `https://you.itch.io`: set `Cors:AllowedOrigins` on the
  server (the deploy workflow reads the `CORS_ALLOWED_ORIGINS` repository variable). Unity's **Build and Run**
  serves from `http://localhost:<port>`, which the API allows in Development.
- **Background tabs.** Browsers pause the game in a hidden tab, so the connection drops after ~30 s and reconnects
  when the player comes back. The feeds then catch up on their own.

## Security notes

- The session (refresh token and guest device secret) is kept in `PlayerPrefs`, unencrypted. Implement
  `ISessionStore` over the platform keystore if your game needs more.
- The match signature proves a result came from the client that started the match, not that the score was earned:
  anyone can read a game's memory. The server bounds what it accepts (minimum duration, score rate); see
  [ADR-0007](https://github.com/DonProblema/liveforge/blob/main/docs/adr/0007-server-validated-score-submission.md).

## How it is built

`Runtime/Core` is plain C# 9 with no Unity dependency. The same files are compiled and tested in .NET by
`clients/Liveforge.Client` in the Liveforge repository, against the real API, so the code Unity compiles is the code
CI tested. `Runtime/Unity` adapts it to the engine. See
[ADR-0013](https://github.com/DonProblema/liveforge/blob/main/docs/adr/0013-unity-client-sdk.md).
