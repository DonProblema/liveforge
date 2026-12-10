# 0007. Server-validated score submission, and what it cannot prevent

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

A leaderboard is only worth something if players trust it. The naive endpoint, `POST /scores { score }`, lets anyone
with a token and `curl` post any number, as often as they like, with no link to an actual match.

Any game whose logic runs on the player's device has the same hard limit: **the server cannot know what happened
inside a match it did not simulate.** Whatever the client sends, a modified client can send too. So the realistic
goal is not "no cheating". It is to make cheating require real effort, to reject results that are impossible, to
limit how fast anyone can try, and to keep the evidence.

## Decision

A score can only be submitted as the **result of a match the server started**.

1. **Start:** `POST /matches { leaderboard }` creates a `MatchSession` with a random 256-bit signing key, a
   start time taken from the server clock and an expiry (the mode's maximum match duration). The key is sent once.
2. **Submit:** `POST /matches/{id}/result { score, signature }`, where the signature is
   `HMAC-SHA256(key, "{matchId:N}:{score}")` in URL-safe Base64 without padding. The server checks, in order:
   - the match exists **and belongs to the caller**; someone else's match answers `404`, like a missing one;
   - the **signature** matches. A bad signature is refused with `422` but does not use up the match;
   - the match is still **open** (one result per match) and **not expired**;
   - the **plausibility rules** of the mode (see below), measured against the duration the **server** observed,
     from match start to submission. A duration reported by the client is never trusted.
3. **Rejections are recorded.** A result that breaks a rule closes the match as `Rejected`, keeping the rule it broke,
   and increments `liveforge.matches.submissions_rejected{leaderboard, reason}`. A spike in one reason or one mode
   is an anti-cheat signal.
4. **Exactly one result per match.** Accepting a result is saved with optimistic concurrency (Postgres `xmin`). Of
   several concurrent submissions for one match, only one succeeds; the rest get `409`.
5. **Retries are safe.** Submitting the same result again returns the original outcome (`200`); only `rank` is read
   live and can differ if other players moved in between (clarified after the load test showed it). If the server
   failed after accepting the result but before recording it, the retry records it, with the original timestamp.
   The best-score upsert is idempotent, so recording twice changes nothing.
6. **Per-player rate limits** on starting matches and submitting results (`429` + `Retry-After`).

### Plausibility rules (per leaderboard)

| Rule | Example (`endless-run`) | Catches |
|------|-------------------------|---------|
| Score range | 0 – 10,000,000 | absurd values, overflow probes |
| Max score per second of match | 2,000/s | "won 1M points in a 20 s match" |
| Min match duration | 15 s | instant submit loops |
| Max match duration (expiry) | 1 h | replaying old match ids |
| Run time ≤ server-measured duration (+1 s) | `time-trial` | "finished in 20 s" claimed after a 10 s match |

The rules are stored on the leaderboard row, so each game mode is tuned separately (and later from the admin panel)
without a deploy.

### Rate limiting: GCRA in Redis

ASP.NET Core's built-in limiters keep their state in each instance's memory. With N instances behind a load
balancer, a player gets N times the limit. The per-player limiter therefore lives in Redis:

- **GCRA** (a token bucket stored as one timestamp per key): a burst, then a steady rate. There is no fixed-window
  edge where twice the limit gets through.
- The check-and-update is **one Lua script**: atomic under concurrency, one round trip, and it uses **Redis' clock**,
  so instance clock skew does not matter.
- It **fails open**: if Redis is down, requests are allowed and `liveforge.rate_limit.store_failures` is incremented.
  Refusing every match during a Redis incident would be a full outage; letting extra matches through is not a
  correctness risk, because every result is still validated.

Anonymous auth endpoints keep the in-memory per-IP limiter. It is a brute-force brake, and approximate limits are
acceptable there.

## Consequences

- Inventing scores, replaying results, submitting instantly and flooding all require real effort, and impossible
  results are rejected and recorded.
- **What this does not stop:** a modified client that plays a real match, waits for a plausible time and submits a
  plausible but better-than-earned score. The signing key is on the device, so the signature proves binding to a
  match, not an honest client. Defending against that needs the game itself to change:
  - server-authoritative simulation, or replay/input-log verification;
  - client attestation (Play Integrity / App Attest);
  - statistical outlier detection over the rejection and score data this design already keeps.
  These are deliberately out of scope.
- Match sessions accumulate. A retention job (delete or archive sessions older than N days, keeping rejected ones
  longer for review) is needed before large scale.
- A result accepted just before a season ends whose recording fails can only be retried until the season closes.
  After that, the retry gets `409 leaderboards.season_closed`. The window is small and the outcome explicit.
