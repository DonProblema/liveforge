# Liveforge

[![CI](https://github.com/DonProblema/liveforge/actions/workflows/ci.yml/badge.svg)](https://github.com/DonProblema/liveforge/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4)
![License: MIT](https://img.shields.io/badge/license-MIT-green)

**A live-services backend for games — player accounts, seasonal leaderboards, server-validated scores, a
double-spend-safe virtual economy and real-time events — built in .NET 10 with production concerns first:
concurrency, idempotency, observability and measured load.**

It exists to show, in working code, how the systems that keep players connected are built and *why* they are built
that way. The design decisions are written down as [ADRs](docs/adr/README.md).

> 🚧 **Status:** MVP done: accounts, seasonal leaderboards, server-validated scores and a virtual economy, load-tested and deployable to Azure Container Apps. Phase 2 so far: live leaderboards over SignalR, rewards (daily streaks, season prizes) and lobby presence. Phase 3 so far: a [Unity client SDK](clients/unity/com.liveforge.client) and matchmaking by level. See the [roadmap](#roadmap).

## Architecture

```mermaid
flowchart LR
    client["Game client (Unity)"] -->|HTTPS| api["Liveforge.Api<br/>(stateless × N)"]
    client <-->|SignalR| api
    api -->|source of truth| pg[("PostgreSQL")]
    api -->|rankings · rate limits · backplane| redis[("Redis")]
    api -->|OTLP| otel["Aspire dashboard /<br/>OpenTelemetry"]
```

PostgreSQL is the system of record; Redis holds only projections that can be rebuilt from it, and short-lived state
(rate limits, presence, the matchmaking queue).
More in [docs/architecture.md](docs/architecture.md).

| Layer | Responsibility |
|-------|----------------|
| `Liveforge.Api` | Minimal API endpoints, auth, rate limiting, SignalR hubs |
| `Liveforge.Application` | Use cases (`SubmitScore`, `Purchase`, …) and ports |
| `Liveforge.Domain` | Entities and invariants, no framework dependencies |
| `Liveforge.Infrastructure` | EF Core (Postgres) and Redis adapters |
| `Liveforge.AppHost` | Aspire orchestration for local development |
| `clients/unity` | Unity client SDK: a UPM package whose C# core is also built and tested in .NET |
| `clients/showcase` | [A web page](clients/showcase/README.md) that plays, cheats and pays twice against a live server, and shows every answer |

## Run it

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download) and Docker.

```bash
dotnet run --project src/Liveforge.AppHost
```

This starts Postgres, Redis and the API, applies database migrations and opens the Aspire dashboard
(traces, metrics, logs). The API reference (Scalar) is at `/scalar` on the API endpoint shown in the dashboard.

In Development the API signs tokens with an ephemeral key. Any other environment requires a persistent EC P-256 key
in `Auth__Jwt__SigningKeyPem` (from a secret store), and the API refuses to start without one:

```bash
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256
```

Run the tests (integration tests spin up real Postgres and Redis with Testcontainers):

```bash
dotnet test --solution Liveforge.slnx
```

## API

Interactive reference (Scalar) at `/scalar`; OpenAPI document at `/openapi/v1.json`. Errors follow
[RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) problem details with a stable `code` (e.g. `accounts.email_taken`).

| Endpoint | Description |
|----------|-------------|
| `POST /api/v1/auth/register` | Create an account (email, password, display name) |
| `POST /api/v1/auth/login` | Log in, returns access + refresh token |
| `POST /api/v1/auth/guest` | Play as a guest with a device id (+ device secret after the first call) |
| `POST /api/v1/auth/link` | Add email and password to a guest account, keeping its progress |
| `POST /api/v1/auth/refresh` | Rotate the refresh token, returns a new pair |
| `POST /api/v1/auth/logout` | End the current session |
| `GET/PATCH /api/v1/players/me` | Read / update display name and avatar |
| `GET /api/v1/leaderboards` | Available leaderboards (sort order, reset schedule) |
| `GET /api/v1/leaderboards/{key}?top=10&season=N` | Top N of the current season, or of a past season |
| `GET /api/v1/leaderboards/{key}/me?range=5` | My rank and score plus the players around me |
| `POST /api/v1/matches` | Start a match on a leaderboard; returns the match id and its signing key |
| `POST /api/v1/matches/{id}/result` | Submit the signed result; returns personal best and current rank |
| `POST /api/v1/matchmaking/ticket` | Look for an opponent of my level in a mode; joining again continues the same search |
| `GET /api/v1/matchmaking/ticket` | How my search is going, or the duel it found; polling keeps the search alive |
| `DELETE /api/v1/matchmaking/ticket` | Stop searching |
| `POST /api/v1/duels/{id}/start` | Start my one attempt in a duel; its result is submitted like any match |
| `POST /api/v1/duels/{id}/forfeit` | Give up, before or after starting, so my opponent does not wait for me |
| `GET /api/v1/duels/{id}` | A duel of mine; scores and rating changes once settled |
| `GET /api/v1/players/me/ratings` | My rating in each mode |
| `GET /api/v1/store/offers` | Store catalog |
| `POST /api/v1/store/purchases` | Buy an offer; requires an `Idempotency-Key` header |
| `GET /api/v1/players/me/wallet` | Balances (a new wallet starts with a welcome grant) |
| `GET /api/v1/players/me/ledger?before=&limit=` | Every currency movement, newest first |
| `GET /api/v1/players/me/inventory` | Items owned |
| `GET /api/v1/rewards/daily` | Daily streak, whether today is claimed, what the next claim pays and when |
| `POST /api/v1/rewards/daily/claim` | Claim today's reward (UTC days); claiming again returns the first claim, unpaid |
| `GET /api/v1/rewards` | Reward inbox: unclaimed rewards such as end-of-season prizes |
| `POST /api/v1/rewards/{id}/claim` | Pay a reward into the wallet; safe to retry |
| `GET /api/v1/presence/lobby?size=20` | How many players are online, and a sample of who |
| `GET /api/v1/presence?playerIds=…` | Online status of up to 100 players (friends list, a leaderboard page) |
| `GET /.well-known/jwks.json` | Public key to verify access tokens (ES256) |

### Live leaderboards (SignalR)

Hub at `/hubs/leaderboards` for signed-in players. The token goes in the `Authorization` header, or as
`?access_token=` where WebSockets cannot set headers (browsers, WebGL builds).

| Direction | Message | What it does |
|---|---|---|
| client → server | `WatchLeaderboard(key)` | Start watching; returns the current top 10 |
| client → server | `UnwatchLeaderboard(key)` | Stop watching |
| server → client | `TopChanged(page)` | The watched top changed (at most once a second per leaderboard) |
| server → client | `Overtaken(notification)` | Someone passed you: who, their score, and your new rank |

Messages reach a player whichever instance they are connected to (Redis backplane). Notifications are best effort and
never slow down a score submission: [ADR-0010](docs/adr/0010-live-leaderboards-with-signalr.md).

**Lobby presence.** Any live connection makes a player online. `/hubs/lobby` also pushes `OnlineCountChanged(count)`
(at most every 2 s, cluster wide, only on change) and answers `GetLobby(size)`. A player on two devices stays online
until both disconnect, and players of a crashed instance expire within 45 s, so there are no ghosts. A deploy takes its
players offline at once: [ADR-0012](docs/adr/0012-lobby-presence-in-redis.md).

**Matchmaking.** The lobby hub also sends `MatchFound(duel)` and `DuelSettled(duel)` to the player concerned.

How sessions, token rotation and reuse detection work: [ADR-0004](docs/adr/0004-authentication-and-sessions.md).
Why a device id alone is not a credential: [ADR-0005](docs/adr/0005-guest-accounts-with-device-secrets.md).
How rankings stay correct when Redis loses data, and how seasons close atomically:
[ADR-0006](docs/adr/0006-leaderboards-postgres-truth-redis-projection.md).

### Submitting a score

Scores are accepted only as the result of a match the server started, once, signed with that match's key and within
the mode's plausibility limits, measured against the duration the server itself observed
([ADR-0007](docs/adr/0007-server-validated-score-submission.md) covers how, and what this cannot prevent).

```http
POST /api/v1/matches
{ "leaderboard": "endless-run" }

201 { "matchId": "019b…", "signingKey": "q3J…", "expiresAt": "…", "minDurationSeconds": 15 }

POST /api/v1/matches/019b…/result
{ "score": 4200, "signature": "<Base64Url(HMAC-SHA256(signingKey, \"{matchId:N}:4200\"))>" }

200 { "score": 4200, "seasonNumber": 3, "isPersonalBest": true, "rank": 12, "bestScore": 4200 }
```

Retrying the same result is safe: it returns the same outcome (only `rank` is live and may have moved). Implausible results get `422` with a stable code
(`matches.too_short`, `matches.score_rate_too_high`, …), and starting matches too fast gets `429` with `Retry-After`.

### Dueling someone of your level

```http
POST /api/v1/matchmaking/ticket
{ "leaderboard": "endless-run" }

200 { "status": "Searching", "search": { "rating": 1000, "ratingGap": 50, "expiresAt": "…", … } }

GET /api/v1/matchmaking/ticket        (every ~5 s; MatchFound on /hubs/lobby tells you sooner)

200 { "status": "Matched", "duel": { "duelId": "019b…", "startBy": "…", "opponent": { "displayName": "Ada", "rating": 1012, … } } }
```

Each player gets one attempt (`POST /duels/{id}/start`, then the usual signed result), and the better score wins. The
accepted rating gap starts narrow and widens while a player waits. Pairs are claimed atomically, so with any number of
API instances nobody is matched twice, and a player who cancels or disconnects drops out of the queue:
[ADR-0014](docs/adr/0014-matchmaking-with-a-redis-queue.md). A player who will not finish can give up, and their
opponent hears the result at once: [ADR-0015](docs/adr/0015-giving-up-a-duel.md).

### Buying without double spending

```http
POST /api/v1/store/purchases
Idempotency-Key: 6f1c0f0e-3b9a-4c43-9d1e-2a7b5c8e9f10
{ "sku": "xp-booster-1h" }

201 { "purchaseId": "…", "price": 300, "balanceAfter": 700, "quantityOwnedAfter": 1, … }
```

Sending the same request again (a retry after a timeout) returns the same receipt with `Idempotent-Replayed: true` and
charges nothing. Concurrent purchases cannot spend the same coins twice (optimistic concurrency on the wallet), every
movement is in an append-only ledger that always sums to the balance, and the database refuses negative balances.
How these layers fit together: [ADR-0008](docs/adr/0008-virtual-economy-without-double-spending.md).

### Rewards, granted exactly once

```http
POST /api/v1/rewards/daily/claim

200 { "streakDay": 7, "reward": { "amount": 500, "balanceAfter": 2150, "claimedNow": true, … }, "nextClaimAt": "2026-12-13T00:00:00+00:00" }
```

Consecutive UTC days build a streak on a weekly schedule (50 → 500 coins on day 7). A double tap or a retry returns the
same claim with `Idempotent-Replayed: true`. When a season closes, the top 100 get prizes in their inbox
(`GET /api/v1/rewards`) to claim. Every API instance runs the grant job, but a conditional update plus a unique
(player, source) key mean a season pays out once, even across crashes. Each payout is a ledger entry pointing at its
reward: [ADR-0011](docs/adr/0011-rewards-daily-streaks-and-season-prizes.md).

## Unity client SDK

A UPM package for Unity 6, WebGL included. It handles what game clients usually get wrong: one token refresh at a
time, retries only where repeating is safe, guests that never lose their account, purchases charged once, and live
feeds that reconnect and catch up by themselves.

```csharp
var client = LiveforgeUnity.CreateClient("https://your-api.example.com");
await client.SignInAsync();                                  // guest on first launch, same account after
var match = await client.Matches.StartAsync("endless-run");
var result = await client.Matches.SubmitAsync(match, score); // signed with the match key
```

Install from git URL `https://github.com/DonProblema/liveforge.git?path=clients/unity/com.liveforge.client`.
The core is plain C# that CI tests against the real API and hubs; the Unity layer adapts HTTP, WebSockets
(a `.jslib` for WebGL) and storage. Guide: [package README](clients/unity/com.liveforge.client/README.md).
Design: [ADR-0013](docs/adr/0013-unity-client-sdk.md).

## Tech stack

ASP.NET Core 10 (Minimal APIs) · EF Core 10 + PostgreSQL · Redis · SignalR · Aspire · OpenTelemetry ·
xUnit v3 + Testcontainers + NetArchTest · k6 · GitHub Actions · Azure Container Apps · Unity 6 (client SDK)

## Load test results

One API instance with Postgres and Redis, on a single 4 vCPU / 15 GB VM that also runs k6, the load generator. Full
methodology, raw output and findings: [docs/performance.md](docs/performance.md).

| Scenario | Result |
|---|---|
| 1,000 concurrent players (browse, play signed matches, buy; retries included) | 0 errors · p95 < 8 ms on every endpoint |
| …with 200 of them holding a live SignalR connection | 11,060 live top updates delivered · 0 errors · HTTP p95 unchanged |
| Stepped throughput (open model) | **~5,800 req/s** with every p95 ≤ 55 ms and 0 errors (host CPU was the limit) |
| Consistency after every run | 0 ledger mismatches · 0 double charges · 0 negative balances · 0 lost results |

The tests also paid for themselves:

- They found that every request read the leaderboard definition and season from Postgres. A per-instance cache cut p95
  at ~3,800 req/s from 653 ms to 34 ms.
- They exposed a race between a season closing and a score being written, now closed by the write itself.

```bash
perf/run.sh load       # or smoke | stress | capacity; needs Linux, .NET 10 SDK, Docker, k6
```

## Design decisions

See [docs/adr](docs/adr/README.md). Deployment to Azure Container Apps (private network, Key Vault, migrations as a
deploy step, OIDC from GitHub Actions): [ADR-0009](docs/adr/0009-deployment-on-azure-container-apps.md) and
[docs/deployment.md](docs/deployment.md).

## Roadmap

**MVP**
- [x] Foundation: layered solution, Aspire, OpenTelemetry, CI, architecture and integration tests
- [x] Player accounts: email/password, ES256 JWT, rotating refresh tokens with reuse detection, profile
- [x] Guest accounts (device id + device secret) and account linking
- [x] Seasonal leaderboards on Redis sorted sets (top N, my rank, ±5 around me), rebuilt from Postgres
- [x] Server-validated score submission (signed match sessions, plausibility checks, Redis GCRA rate limiting)
- [x] Virtual economy: wallet, inventory, store catalog, idempotent purchases, ledger
- [x] k6 load tests with published results ([docs/performance.md](docs/performance.md))
- [x] Deployment to Azure Container Apps as code: Bicep, OIDC deploy workflow, migrations job ([docs/deployment.md](docs/deployment.md))

**Phase 2**
- [x] Real-time with SignalR: live leaderboard and overtaken notifications, Redis backplane ([ADR-0010](docs/adr/0010-live-leaderboards-with-signalr.md))
- [x] Lobby presence: who is online across instances, crash-safe leases, one broadcast per interval ([ADR-0012](docs/adr/0012-lobby-presence-in-redis.md))
- [x] Rewards: daily login streaks, end-of-season prizes in an inbox, paid exactly once ([ADR-0011](docs/adr/0011-rewards-daily-streaks-and-season-prizes.md))
- [ ] Admin panel (catalog, seasons, audited balance adjustments)

**Phase 3**
- [x] Unity client SDK: UPM package, WebGL-ready, tested against the real API ([ADR-0013](docs/adr/0013-unity-client-sdk.md))
- [ ] Unity sample game: [Running Worker](https://github.com/DonProblema/running-worker) on Liveforge
- [x] Basic MMR matchmaking: score duels, Elo ratings, a Redis queue that widens with the wait ([ADR-0014](docs/adr/0014-matchmaking-with-a-redis-queue.md))

## License

[MIT](LICENSE)
