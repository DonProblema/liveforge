# 0011. Rewards: daily streaks and season prizes, granted exactly once

- **Status:** Accepted
- **Date:** 2026-12-12

## Context

Rewards are free currency, so a bug pays out real economic value. The failure modes are the economy's again
([ADR-0008](0008-virtual-economy-without-double-spending.md)), plus two of their own:

- **Double daily claim:** the client double-taps "Claim", or retries after a timeout, or two devices claim at once.
- **Double season prize:** every API instance runs the rollover job. Two of them grant the same season, or one
  crashes halfway and the next tick grants it again.
- **Lost prize:** an instance closes a season and dies before granting its prizes.
- **Surprise payout on deploy:** seasons closed before rewards existed suddenly pay out.

## Decision

**1. One table of rewards, keyed by what they are for.** A `rewards` row records currency owed to a player: kind,
amount, description, and a **source key**, such as `daily:2026-12-12` or `season:{season id}`. A **unique index on
(player_id, source_key)** is the guarantee behind "once". Whatever retries, reruns or concurrent instances do, the
second insert fails or does nothing. Claiming credits the wallet with a ledger entry that **references the reward**
(`reason = Grant`), so every coin a reward paid traces back to its cause. A claimed reward keeps `balance_after`, so
a repeated claim returns the original answer, as a purchase replay does.

**2. Daily login: claim pays immediately, idempotent per UTC day.** `POST /rewards/daily/claim`, in one transaction:
advance the streak (`daily_streaks`, one row per player, `xmin` concurrency), create the reward for today's source
key, credit the wallet, write the ledger entry.
- The streak continues if the last claim was yesterday and restarts at day 1 after a gap. The weekly schedule
  (50, 75, 100, 150, 200, 250, **500** coins) then starts over.
- A second claim the same day returns the first one with `Idempotent-Replayed: true` and pays nothing.
- Racing claims: the loser hits the unique index or a stale `xmin`, discards its changes and replays the winner.
  A claim that finds a streak already advanced today, committed between its two reads, also replays rather than
  answering `409`. A unit test reproduces that interleaving.
- Days are **UTC** calendar days, the same for every player. The status endpoint returns `nextClaimAt` so the client
  can show a countdown.

**3. Season prizes: granted by the rollover job, set-based, once per season.** After closing ended seasons, each
rollover tick grants prizes for closed seasons with `prizes_granted_at IS NULL`, in one transaction:
1. `UPDATE seasons SET prizes_granted_at = now WHERE id = … AND status = 'Closed' AND prizes_granted_at IS NULL`.
   Only one instance's update matches, and its row lock makes the others wait and then match nothing. An active
   season, whose final ranks are not written yet, is never granted.
2. A single `INSERT … SELECT` joins the frozen `final_rank`s with the prize tiers (`unnest` of the tier arrays) and
   inserts every winner's reward `ON CONFLICT (player_id, source_key) DO NOTHING`. A season with thousands of
   winners is one statement, not thousands of round trips.

A crash anywhere rolls the whole step back and leaves the season waiting for the next tick. Closing and granting are
separate steps, so a lost grant is retried rather than lost. The tiers are the same for every leaderboard for now
(#1: 5,000 · #2–3: 2,500 · #4–10: 1,000 · #11–100: 250).

**4. Prizes go to an inbox; the player claims them.** `GET /rewards` lists unclaimed rewards and
`POST /rewards/{id}/claim` pays one. That costs one request, but it gives the client a moment to celebrate ("You
finished #2!"). It also keeps the wallet credit on the same idempotent, `xmin`-protected claim path as the daily
reward. Another player's reward reads as `404`, which does not reveal that it exists.

**5. No retroactive payouts.** The migration marks seasons already closed as granted, so deploying this does not mint
coins for history.

**6. Verified under load.** `perf/verify.sql` checks after every k6 run that each claimed reward has exactly one
matching ledger grant, and that no grant exists without a claimed reward. The k6 shoppers claim their daily reward,
and some of them double-tap it.

## Consequences

- Every payout is auditable: reward → ledger entry → balance, and the existing "ledger sums to balance" check keeps
  covering it.
- Prizes are not credited until claimed. Unclaimed prizes are a liability that analytics can see, and a later
  expiry policy would only need a background job.
- Reward amounts live in code (`DailyRewardSchedule`, `SeasonPrizeTable`). Tuning them without a deploy, or giving
  each leaderboard its own prize table, is a job for the admin panel.
- A UTC day boundary is simple and fair to compare, but a player in UTC−8 sees the reset in the afternoon.
  Per-player time zones would need a stored zone, plus a rule against changing it to claim twice.
- Not done yet: a SignalR `RewardGranted` push, so the client learns about a prize without polling the inbox.
