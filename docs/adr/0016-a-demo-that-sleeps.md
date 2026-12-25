# 0016. A public demo that costs nothing while nobody looks

- **Status:** Accepted
- **Date:** 2026-12-24

## Context

Think of a shop window with a motion sensor. It should light up when somebody walks past, and not burn electricity all
night for an empty street. And because anyone can reach it, nothing in it should be breakable or valuable.

The production deployment ([ADR-0009](0009-deployment-on-azure-container-apps.md)) is a shop that is always open: the
API scales to zero, but Postgres and Redis are billed by the hour whether or not anyone plays. For a demo visited a few
times a week, that is paying for an empty street. It also lets anybody register an email and choose a public name, which
is right for a game and wrong for an unattended page.

## Decision

**1. A separate template, `infra/demo.bicep`, not switches in the production one.** The two have opposite goals
(private network and managed services; nothing running). Switches would make the production template harder to trust.

**2. Redis runs beside the API, in the same replica.** It is started empty with every cold start and lost with every
sleep. That is acceptable because Redis never was the truth ([ADR-0006](0006-leaderboards-postgres-truth-redis-projection.md)):
rankings are rebuilt from Postgres on the first read, and rate limits, presence and the matchmaking queue only matter
while somebody is connected. The price is `maxReplicas: 1`, since two replicas would have two different Redis.

**3. Postgres is any serverless Postgres with a connection string.** It is reachable over the internet, with TLS and a
password, instead of a private network.

**4. The server rests when it has nothing to do.** The matchmaking job used to query Postgres every second forever,
which keeps a serverless database awake. Now, after a round with nobody waiting and no open duel, it waits for a signal:
starting a search wakes the job of that instance at once, and so does polling one. `Matchmaking:IdleTickInterval`
(30 s, 30 min in the demo) only bounds how long a duel left behind by a crashed instance waits. This applies to
production too, where it saves queries and changes nothing a player can notice.

**5. `Accounts:GuestsOnly`.** Registering and linking an email, and choosing a display name, answer
`403 accounts.guests_only`. So the demo stores no personal data, and nobody can write on a page with someone's name on
it. A refusal at the API holds whatever client calls it.

**6. `endless-run` is tuned for its game.** Matches count from 5 s instead of 15: in Running Worker, somebody who has not
found the jump button yet is out in about 10 s, and their first result was rejected as implausible. The score rate limit
still applies, and is what bounds an invented score. The board resets monthly instead of weekly, so it is not empty every
Monday. A season already open when this migration runs ends on its own date, prizes included; the monthly one starts
alongside it.

**7. The image is compiled ahead of time (ReadyToRun).** The first visitor waits for a cold start, so it is worth a
larger image.

## Consequences

Measured with the published image, 0.4 CPU, and Postgres and Redis on the same machine:

| | Before | After |
|---|---|---|
| Container start to first leaderboard | 9.1 s | 5.6 s |
| Postgres statements while idle, in 20 s | one settlement query a second | 0 |

- A real cold start also includes scheduling the replica, pulling both images and waking the database, which these
  numbers do not. A page in front of the demo should say it is waking up, and wake it as soon as it loads.
- While asleep, live connections do not exist; nothing is pushed to anyone. Clients reconnect, as they do after a deploy.
- Matches in progress survive a sleep (they are in Postgres). A search for an opponent does not.
- With `keepAwake`, the replica stays up and is billed for it. Postgres can still sleep between visits.
- Old rows are never deleted: guests, matches and scores accumulate slowly in the demo database.
