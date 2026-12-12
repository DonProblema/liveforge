# 0010. Live leaderboards with SignalR and a Redis backplane

- **Status:** Accepted
- **Date:** 2026-12-11

## Context

Players want to know right away when someone passes them, and a results screen should show the top moving without
refreshing. Polling `GET /leaderboards/{key}` every few seconds from every open client costs a request per client
per poll, almost always for nothing, and still feels late.

The API runs as several instances (ADR-0009). A player's connection lives on one of them, but the score that passed
them can be submitted on any other.

Notifications also must not get in the way of what matters: a score submission must not fail or slow down because a
push could not be sent.

## Decision

**1. One SignalR hub, `/hubs/leaderboards`, for signed-in players.**
- `WatchLeaderboard(key)` joins the leaderboard's group and returns its current top, so a client needs no separate
  request. It joins *before* reading the top, so an update that lands in between is sent, never missed.
- Server-to-client messages:
  - `TopChanged(page)`: sent to the connections watching that leaderboard.
  - `Overtaken(notification)`: sent to every connection of the player who was passed. It says who passed them, that
    player's score, and the passed player's new rank.
- Players are addressed by the token's `sub` (player id), not a connection id, so all of a player's devices hear it.
- SignalR negotiates the transport (WebSockets, then Server-Sent Events, then long polling) and has clients for .NET,
  which covers Unity, and for JavaScript, which covers WebGL builds. Its JSON protocol is simple enough to speak
  over a raw WebSocket; the k6 test does exactly that.

**2. Who was passed: computed by Redis, atomically, with the write.**
- Recording a better score runs one Lua script that reads the rank, writes with `ZADD GT|LT CH`, reads the new rank
  and returns the players now one place lower.
- A single round trip, and one consistent snapshot that no concurrent write can interleave with. Separate calls could
  report players who were never actually passed.
- Only the nearest **three** are notified. A newcomer who jumps to first place passes everyone, but telling 50,000
  players helps no one.
- Nothing is reported while the ranking is still being reloaded from Postgres (ADR-0006), because ranks would be
  wrong then. The score itself is always recorded.

**3. Off the request path, best effort.**
- Use cases report events to `ILeaderboardEvents` (Application layer). Its contract: return immediately, never throw.
- The API implements it with a bounded in-memory queue (10,000 events) and a background `LeaderboardNotifier`.
- If notifications fall behind, new events are **dropped and counted** (`liveforge.realtime.events_dropped`) rather
  than buffered without limit or allowed to slow down submissions.
- A lost "you were overtaken" is acceptable; a lost or slow score is not. Rankings remain the source of truth, and
  `WatchLeaderboard` and the REST endpoints always return the current state.

**4. Coalesced top updates.**
- A new best inside the top 10 only marks the leaderboard as changed. Every second (`Realtime:TopChangesInterval`),
  the notifier sends each changed top once, read fresh.
- 500 submissions in that second become one message carrying the latest state. Clients need the current top, not
  every intermediate one.
- Each instance coalesces its own events, so with N instances a top can be pushed up to N times per interval.
  Acceptable at this size; a shared Redis "dirty" set would bring it down to one.

**5. Redis backplane between instances.**
- `AddStackExchangeRedis` relays group and user messages through Redis pub/sub, so a message sent by the instance
  that recorded the score reaches the player's connection on any instance. A test proves it with two hosts.
- It uses the same Redis as the rankings, with channels prefixed `lf:signalr`.
- The backplane is pub/sub: a message published while an instance is disconnected from Redis is lost for that
  instance. That is consistent with "best effort" above.

**6. Tokens in the query string, only for hubs.**
- Browsers, and therefore WebGL builds, cannot set headers on a WebSocket, so the access token arrives as
  `?access_token=`.
- The API accepts it only on `/hubs/*`, so a token pasted into a normal URL does not authenticate there. A test
  covers that too.
- Access tokens are short-lived (15 minutes, ADR-0004). Query strings can end up in logs, which is the usual
  trade-off for WebSockets.

## Consequences

- **Connections are long-lived and stateful.**
  - Load balancers need WebSocket support and session affinity: standard SignalR clients negotiate in one request
    and connect in the next, and with several replicas both must reach the same one. The Container Apps ingress
    (`infra/api.bicep`) now has sticky sessions on; it supports WebSockets natively.
  - Scaling on in-flight HTTP requests counts open connections too; the scale rule should be revisited once real
    traffic shows how many concurrent connections a replica holds.
- **Load test:** 200 of the 1,000 simulated players kept a connection open, reconnecting every minute. Every
  connection got the live top, with no errors and HTTP latency unchanged (p95 under 7 ms). The API's peak CPU went
  from 44% to 74% of a core ([docs/performance.md](../performance.md)).
- **What is not guaranteed:** delivery. There is no replay of missed messages after a reconnect; the client calls
  `WatchLeaderboard` again and gets the current state. A client that must know about every overtake would need a
  stored inbox, which is more than a leaderboard needs.
- **Follow-ups:**
  - Presence (who is online, lobby counts), which would need per-connection state in Redis with expiry.
  - A shared coalescing set across instances.
  - Azure SignalR Service, if connection counts grow beyond what the API replicas should hold.
