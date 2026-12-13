# 0012. Lobby presence: Redis entries renewed by heartbeat, one broadcast per interval

- **Status:** Accepted
- **Date:** 2026-12-13

## Context

"Who is online" sounds trivial: add the player on connect, remove them on disconnect. With several API instances
behind a load balancer, that breaks in ways players see:

- **Ghosts:** an instance crashes or is redeployed; its disconnect handlers never run, and its players stay "online"
  forever.
- **Premature offline:** a player has the game open on a phone (instance A) and in a browser (instance B). Closing
  the browser must not mark them offline.
- **Reordering:** a quick disconnect and reconnect can reach Redis in the wrong order and leave a connected player
  offline.
- **Fan-out:** pushing every arrival and departure to every lobby client is O(n²) messages. At 1,000 players that is
  a million messages for one wave of logins. With N instances each broadcasting what it saw, it is also N times
  over.

## Decision

**1. Presence is a lease, not a flag.** Each instance renews the players it holds every 15 s (`HeartbeatInterval`)
for 45 s (`Ttl`). A crashed instance stops renewing, and its players expire within the TTL; nothing ever has to
clean up after it. The TTL must cover at least two heartbeats (validated at startup), so one slow renewal does not
make anyone flicker offline.

**2. Two Redis structures, kept in step by Lua scripts:**
- `online`: a sorted set, player → expiry (Unix ms). Count = `ZCOUNT (now +inf`, list = `ZRANGE … BYSCORE REV`,
  "are these 100 players online" = one `ZMSCORE`.
- `p:{player}`: a hash, instance → that instance's expiry. Leaving removes only this instance's field, and the
  player goes offline only when no unexpired field remains. That covers the phone and browser case across instances.

Each script runs atomically, so a touch and a leave from different instances cannot interleave. All keys share the
`{presence}` hash tag, so this also runs on Redis Cluster (in one slot; millions of players would shard by player).

**3. Connections are counted per instance, and changes are serialised per player.** `PresenceTracker` counts each
player's live connections on this instance, on any hub. Only the first connection touches Redis and only the last
disconnect leaves. Changes for the same player go through a striped lock (64 stripes), so Redis sees them in order.
A connect is counted even if the connection aborts mid-way, so it always balances the disconnect that follows.

**4. Any live connection means online.** Both `/hubs/lobby` and `/hubs/leaderboards` feed the tracker, so a player
watching a leaderboard is online without a second socket. The lobby hub adds the online count feed and `GetLobby`.

**5. One broadcast per interval, cluster wide.** Every instance ticks every 2 s, but a short Redis lock lets one win
each interval. The winner removes expired players, then compares a version counter (bumped by every arrival and
departure) with the last broadcast version. Only if it moved does it push `OnlineCountChanged(count)` to the lobby
group, once, through the SignalR backplane. Clients get at most one small message per interval, whatever the number
of players or instances. It is a count, not a stream of names: whoever wants the names asks
(`GetLobby`, `GET /presence/lobby`).

**6. Best effort, never in the way.** If Redis is down, connecting still works. The tracker logs it and counts a
failure, and the next heartbeat restores the entries. Presence queries return `503 presence.unavailable` rather than
a wrong answer.

**7. Graceful shutdown leaves at once.** On a deploy, the stopping instance takes its players offline immediately
instead of after the TTL. Clients that reconnect to another instance come straight back online.

## Consequences

- After a crash, players show online for up to 45 s. A shorter TTL means more renewals: each instance sends one
  script call per 500 players per heartbeat.
- The lobby list is a sample (most recently renewed first, up to 100), not a paginated directory. A social game
  would query presence for a friends list instead (`GET /presence?playerIds=…`, up to 100 ids).
- No "appear offline" setting yet; it would be a flag checked before touching.
- Found while testing: two hosts in one process holding the same signing key shared a cached signature provider,
  so disposing one broke token validation on the other. Each key now has its own provider cache, with a regression
  test.
