# 0006. Leaderboards: Postgres as source of truth, Redis sorted sets as a rebuildable projection

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

Leaderboards are the most read-heavy feature of a live game: every results screen asks for the top N and for "where
am I", and a popular board takes thousands of score writes per minute. Players also notice immediately when a
ranking is wrong, when a better score is lost or when a season ends with different standings than the ones shown.

Redis sorted sets answer rank queries in `O(log N)` and are the standard tool for this. But Redis is usually run as a
cache: a restart without persistence, a failover that loses the last writes, or an eviction policy can drop data.
A ranking that only lives in Redis can silently lose scores.

## Decision

**Postgres holds the truth; Redis is a projection that can always be rebuilt from it.**

- **Seasons:** each leaderboard resets on a UTC calendar (weekly Monday 00:00, monthly on the 1st), as half-open
  windows. Seasons are opened lazily by the first write or read, with an `INSERT … ON CONFLICT DO NOTHING`, so
  concurrent instances agree on a single season row.
- **Best score only:** `score_entries` keeps one row per (season, player). A single
  `INSERT … ON CONFLICT DO UPDATE … WHERE excluded.score > e.score` statement replaces the stored score only when the
  new one is strictly better. There is no read-modify-write in C# and no lost update under concurrent submissions.
- **Ties:** the player who reached the score first ranks higher. Redis can only sort by one number, so the ranking
  score is encoded as `score · 2²² + tiebreak`, where the tiebreak is the seconds elapsed since the season started,
  inverted for higher-is-better boards. Scores are capped at `int.MaxValue`, so the encoded value stays below 2⁵³ and
  is exact as a double. Postgres sorts by `(score, achieved_at, player_id)`, which is the same order.
- **Redis writes** use `ZADD GT` / `ZADD LT`: a stale or reordered write can never lower a player's best.
  The Postgres write happens first; if the Redis write then fails, the request still succeeds and a metric
  (`liveforge.leaderboard.ranking_store_failures`) records the gap.
- **Self-healing:** a `:ready` marker is set once a season's sorted set has been fully loaded. If the marker is
  missing (Redis lost the data), the next read takes a short Redis lock and reloads the season from Postgres in
  batches, again with `ZADD GT/LT`, so the reload merges safely with writes arriving at the same time.
- **Fallback:** if Redis is unreachable, reads are answered from Postgres with window functions. That is slower, but
  correct. Closed seasons are always read from Postgres.
- **Season close:** a background service on every instance closes ended seasons. The close is one transaction:
  a conditional `UPDATE seasons SET status = 'Closed' WHERE status = 'Active'` (exactly one instance wins), then
  `final_rank` is written with `ROW_NUMBER()`. Score inserts read the season row `FOR SHARE`, so they wait for the
  close and then match no row. No score can land in a season after its final ranks are written. Once a season is
  closed, its Redis keys expire after 7 days.
- **Keys:** `lf:rank:{seasonId}` with a hash tag, so a season's keys stay in one Redis Cluster slot.
- **Caching:** the public top-N endpoint is output-cached for 2 seconds. Under load, many clients share one Redis
  read, and a ranking 2 seconds old is acceptable for a results screen. "My rank" is per player and never cached.

## Consequences

- Losing Redis costs latency, never correctness. This is verified by integration tests that wipe the sorted set
  and that point the API at an unreachable Redis.
- Every score costs one Postgres write. For far higher write rates the next step would be a write-behind queue;
  this is deliberately not built until load tests show it is needed.
- Redis should run with `maxmemory-policy noeviction` (or a dedicated instance). Eviction would not break
  correctness, but it would turn every read of an evicted season into a rebuild.
- Tie-breaking has one-second resolution. Two players who reach the same score in the same second are ordered by
  player id, consistently in Redis and Postgres.
- A season's ranking is computed when the season closes. Prizes (Phase 2) read `final_rank` and never a live,
  still-moving ranking.
