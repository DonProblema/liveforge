# Performance

Measured with [k6](https://k6.io) against the API's release container image, Postgres and Redis. Every number here
comes from a run whose full output is committed in [`perf/results`](../perf/results). How to reproduce it is at the
end of this page.

## Summary

| | Result |
|---|---|
| **1,000 concurrent players** (realistic mix, 4 min hold) | 0 errors, every p95 under 8 ms, 100% of checks passed |
| **Live connections** (200 of the 1,000 on SignalR) | 11,060 live top updates delivered, 0 errors, HTTP p95 unchanged |
| **Throughput** (open model, stepped) | **~5,800 req/s** with every p95 ≤ 55 ms and 0 errors; the limit was the host's CPU, shared with k6 |
| **Correctness under load** | 0 inconsistent wallets, 0 double charges, 0 negative balances, 0 lost results |
| **Optimisation found by the tests** | Per-instance caching of leaderboard definitions and the current season: p95 at ~3,800 req/s fell from 653 ms to 34 ms (`/me`) and from 966 ms to 36 ms (purchases) |

## Setup

- **Host:** one 4 vCPU (Intel Xeon) / 15 GB Linux VM. **The API, Postgres, Redis _and_ k6 all run on it**, so they
  compete for the same four cores. This is a conservative setup: k6 alone takes a large share of the CPU at the higher
  rates.
- **API:** one instance of the chiseled release image built by `dotnet publish /t:PublishContainer`, `Production`
  environment, Npgsql pool of 100.
- **Postgres 17** (`shared_buffers=512MB`, `max_connections=200`) and **Redis 7** (no persistence, `noeviction`).
- Schema applied with the EF Core migrations bundle, as a deploy step would.
- Every container uses host networking (see [Findings](#findings) for why).
- Each run starts from empty databases.

## 1. Realistic load: 1,000 concurrent players

The closed model: 1,000 virtual users, each a real player with think times, ramped up over 1 min and held for 4 min
([`load` profile](../perf/k6/liveforge.js)).

| Share | Flow |
|---|---|
| 65% | **Browsers**: open the leaderboard, check their rank, look around |
| 30% | **Players**: sign in as a guest, start a match, play 16–40 s, submit a signed result, look at their rank. 10% of them resend the result, as a client would after a timeout |
| 5% | **Shoppers**: sign in, browse the store, buy three offers. 20% replay a purchase with the same idempotency key |

Since rewards were added (2026-12-12), shoppers also claim their daily reward first, and 20% double-tap it. The
results on this page come from earlier runs; the new step was checked with the `smoke` profile (0 errors, every
consistency check at 0 violations, including the two reward checks: [raw output](../perf/results/smoke-20261212T135658Z.txt)).

Results ([raw output](../perf/results/load-20261210T194457Z.txt)):

| Endpoint | p95 | Threshold |
|---|---:|---:|
| `GET /leaderboards/{key}` (top 10) | 0.46 ms | 100 ms |
| `GET /leaderboards/{key}/me` | 2.55 ms | 150 ms |
| `GET /players/me/wallet` | 3.16 ms | 150 ms |
| `POST /auth/guest` | 4.02 ms | 250 ms |
| `POST /matches` | 2.78 ms | 200 ms |
| `POST /matches/{id}/result` | 7.13 ms | 250 ms |
| `POST /store/purchases` | 6.35 ms | 250 ms |

- 53,203 requests, 0 failed, 100% of checks passed.
- 2,859 match results accepted, 4,557 purchases.
- 1,187 retries and replays all returned the original outcome, and none of them charged twice.
- Peak CPU: API 44% of one core, Postgres 16%.

With realistic pacing, 1,000 players produce only about 150 req/s. Most of a player's time is spent playing or looking
at a screen. The interesting question is how far one instance goes beyond that, which is what the next test measures.

### With live connections

Since live leaderboards were added ([ADR-0010](adr/0010-live-leaderboards-with-signalr.md)), the `load` profile
includes a fourth kind of player. **Watchers** have the game open on a results screen:
- Each one signs in and opens a WebSocket to `/hubs/leaderboards` with the token in the query string, as a browser or
  WebGL build would.
- It speaks SignalR's JSON protocol directly and calls `WatchLeaderboard`.
- It keeps the connection for a minute, then reconnects.

The mix is now 450 browsers, 300 players, 50 shoppers and **200 watchers**: still 1,000 concurrent users.

Results ([raw output](../perf/results/load-20261211T223023Z.txt)):

| | |
|---|---|
| Connections | 1,066 sessions, 100% connected, handshaken and watching; connect p95 1.0 ms |
| Live top updates delivered | 11,060 (about one per watcher per second at most, as coalesced) |
| HTTP, same endpoints as above | 0 failed; p95 0.56 ms (top) to 6.75 ms (result submission) |
| Peak CPU | API 74% of one core (44% without connections), Postgres 12% |
| Consistency checks | all 0 |

Holding connections and pushing updates costs the API CPU, not latency. That is the number to watch when sizing
replicas for connection-heavy traffic.

### With presence and rewards

Since lobby presence ([ADR-0012](adr/0012-lobby-presence-in-redis.md)), every watcher's connection also makes it
online. Each watcher checks that the lobby counts it, and after the run `perf/run.sh` fails if anyone is still
online. Shoppers also claim their daily reward and sometimes double-tap it. Same mix, same 1,000 users
([raw output](../perf/results/load-20261213T035116Z.txt)):

| | |
|---|---|
| Checks | 50,038 of 50,038 passed, including "online while connected" and daily-claim replays |
| HTTP | 46,941 requests, 0 failed; p95 0.43 ms (top) to 6.35 ms (result submission); `GET /presence/lobby` 2.07 ms |
| Connections | 1,066 sessions; connect p95 1.1 ms; 8,283 live top updates |
| After the run | **0 players still online**: every disconnect was recorded, with no ghosts |
| Peak CPU | API 79% of one core (74% before presence), Postgres 15% |
| Consistency checks | all 0, including the two reward checks |

## 2. Throughput: how far one instance goes

The open model: requests arrive at a fixed rate whatever the response time, so a slow server cannot slow the test down
and hide its own latency. The rate rises in five steps: each one ramps up for 15 s and holds for 45 s, and only the
hold is measured ([`capacity` profile](../perf/k6/liveforge.js), per-step numbers by
[`perf/analyze.py`](../perf/analyze.py)). The mix stresses the hot paths:

- **Leaderboard top**, which every results screen loads.
- **A player's own rank**, which is always computed and never cached.
- **New players buying**: sign in, open the wallet and make a purchase, which is a transaction with a ledger entry.

p95 latency in ms per step ([raw output](../perf/results/capacity-20261210T192612Z.txt)):

| Step | Total req/s | top | /me | wallet | guest sign-in | purchase | Errors |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | ~630 | 0.6 | 3.4 | 3.5 | 4.1 | 7.0 | 0 |
| 2 | ~1,230 | 0.6 | 2.9 | 3.0 | 2.9 | 5.6 | 0 |
| 3 | ~2,480 | 1.5 | 7.2 | 5.5 | 5.5 | 9.7 | 0 |
| 4 | ~3,880 | 4.2 | 18.0 | 10.2 | 11.4 | 18.3 | 0 |
| 5 | **~5,800** | 14.8 | 54.9 | 30.4 | 31.1 | 50.1 | 0 |

- At step 5 the host was at 93% CPU: API 154% of a core, Postgres 119%, Redis 8%, and k6 used the rest.
- k6 could not start under 0.1% of the planned iterations in time (`dropped_iterations`).
- The latency climbs because the box is full, not because of locking or a pool running dry. The API's own breaking point
  is therefore higher than what this host can show. Finding it needs a separate load-generator machine.
- 878,451 requests and 31,498 purchases, with 0 errors and all consistency checks clean.

## 3. The optimisation these tests found

The first capacity run showed `/me` and purchases degrading much faster than the cached top-10. Postgres was the
busiest process (127% of a core), even though those endpoints should mostly hit Redis or a single wallet row.

The reason: every request resolved the leaderboard definition by key and the current season by date, which is two
queries that almost never change. Both are now cached per instance
([`CachedLeaderboardLookups.cs`](../src/Liveforge.Infrastructure/Persistence/Caching/CachedLeaderboardLookups.cs)):

- **Definitions** are cached for 1 minute. Misses are not cached, so a new leaderboard shows up immediately.
- **The current season** is cached for 30 s, and never past the end of its window, so a season rollover is seen on
  time.
- **Closed seasons stay safe.** The score write locks the season row (`FOR SHARE`) and reports a season closed since it
  was cached. A stale cache cannot write into a closed season (see `ScoreEntryStore.SubmitBestAsync`).

Same capacity profile, p95 in ms, before and after the cache:

| Step | Endpoint | Before | After |
|---:|---|---:|---:|
| 3 (~2,400 req/s) | `/me` | 59.2 | 18.6 |
| 3 | purchase | 55.5 | 20.2 |
| 4 (~3,800 req/s) | top | 146.4 | 10.0 |
| 4 | `/me` | 652.7 | 34.1 |
| 4 | wallet | 597.6 | 22.6 |
| 4 | purchase | 966.4 | 36.4 |

Postgres peak CPU fell from 127% to 85% of a core. Both runs in this table went through Docker's port proxy, which was
removed afterwards (see [Findings](#findings)), so compare them with each other, not with section 2.

## Findings

Load testing is for finding things. These are the ones it found:

1. **Leaderboard lookups hit Postgres on every request.** Fixed by the per-instance cache above.
2. **A retried result returned a different `rank`.** Under load, 2 of 271 retries differed from the original response.
   Each time the difference was the rank, because another player had overtaken this one in between. The rank is read
   live by design (ADR-0007); the docs now say so, and the k6 check compares everything except `rank`.
3. **A season closing between the read and the write.** Reviewing the hot path while profiling showed that the "is the
   season still open?" check and the score write were separate steps. The write now locks the season row and reports a
   closed season itself, in the same statement.
4. **Docker's userland port proxy crashed at ~5,000 req/s.** The API container kept running, but every new connection
   was refused. The proxy also added a hop to every request; nothing like it sits in front of the API in production.
   The perf stack now uses host networking. At the same rates, p95 fell by roughly half and the crash went away.
5. **A flaky integration-test fixture.** It turned up while running the suite repeatedly during this work:
   `WebApplicationFactory` keeps its derived factories in a list that is not thread-safe, so tests that created them
   in parallel occasionally failed on disposal. Creation is now serialised.
6. **The test's own bugs count too.** k6 parses JSON into objects that do not keep the response's key order, so
   comparing two of them with `JSON.stringify` failed at random. The retry check now sorts keys first.

## Consistency checks

After every run [`perf/verify.sql`](../perf/verify.sql) checks the database directly. Every run above ended with all
of these at 0:

- wallets whose balance differs from the sum of their ledger entries;
- purchases without exactly one matching ledger debit;
- negative balances;
- matches with an accepted result but no leaderboard entry.

## Reproduce

Requirements: Linux (the stack uses host networking), the .NET 10 SDK, Docker with compose, k6, openssl and python3.
Ports 8080, 55432 and 56379 must be free.

```bash
perf/run.sh smoke      # ~1 min: every flow at least once (also run by CI on demand)
perf/run.sh load       # ~6 min: 1,000 concurrent players
perf/run.sh stress     # ~6 min: 3,000 concurrent players
perf/run.sh capacity   # ~6 min: stepped throughput, with a per-step latency table
```

`run.sh` takes care of the whole run:

1. Builds the release image and the migrations bundle.
2. Starts fresh Postgres and Redis and applies the schema.
3. Starts the API with a newly generated signing key.
4. Runs k6 while sampling CPU and memory.
5. Runs the consistency checks and tears everything down.

Output goes to `perf/results/<profile>-<timestamp>.{txt,json,stats.csv}`. Set `KEEP_STACK=1` to leave the stack
running afterwards.

Absolute numbers depend on the machine. On a host where k6 runs elsewhere, expect higher throughput.
