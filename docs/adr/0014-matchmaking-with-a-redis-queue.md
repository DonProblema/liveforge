# 0014. Matchmaking: score duels, Elo ratings and a Redis queue

- **Status:** Accepted
- **Date:** 2026-12-24

## Context

Think of a chess club on a busy evening. People sign up at the desk, and the organiser seats those of similar level
against each other. Someone who has waited a while gets a slightly uneven opponent rather than none. Someone who went
home must not be called to a table, and nobody is seated at two tables at once.

A matchmaking service is that organiser with several desks (API instances) sharing one sign-up list, for players who
double tap, lose their connection or change their mind at the exact moment they are being seated. It also needs a
trustworthy notion of "level", which means knowing who really won.

The games Liveforge targets play solo runs for a score ([Running Worker](https://github.com/DonProblema/running-worker)
is an endless runner). There is no shared simulation and no game server to connect two players to.

## Decision

**1. A match is a duel by score.** Two players, one mode (leaderboard), one attempt each; the better score wins, in
the mode's own sort order. Each attempt is an ordinary signed match session, so a duel inherits all the checks of
[ADR-0007](0007-server-validated-score-submission.md), its score also counts for the leaderboard, and **no client ever
reports who won**. A player who does not start within 60 s, abandons the run or submits an implausible score has no
score, and loses to one who does. If neither has one, nothing is rated. The opponent's score stays hidden until the
duel is settled, or the second player would know exactly what to beat.

**2. Level is an Elo rating per mode**, in Postgres. Everybody starts at 1000. The rating gap predicts the result, and
a rating moves by how much the result surprised the prediction (K = 20; K = 40 during a player's first 10 duels, so
newcomers reach their level soon). Glicko-2 or TrueSkill also model how uncertain a rating is and handle teams. For
one against one, Elo is enough and easy to explain to a player.

**3. The accepted gap widens with the wait.** It starts at ±50 and grows by 10 per second up to ±400 (about 10 to 1
odds). Every second, whoever has waited longest chooses first and gets the closest opponent **whose own window also
accepts them**, so a player who just arrived is not dragged into an uneven match by someone else's impatience. With
nobody within ±400 the player keeps waiting. The ticket shows the current gap and when they joined, so the game can
offer a solo run instead. All of these are settings (`Matchmaking:*`).

**4. A ticket in Redis is a lease, one per player.** `t:{player}` is a hash that expires after 15 s unless the client
polls. `q:{mode}` is a sorted set by arrival that only indexes the tickets: entries whose ticket is gone are ignored
and removed. This covers the awkward cases without any cleanup job:

| What happens | Result |
|---|---|
| Double tap, retry, second device | The same search continues; its place in the queue is kept |
| Joining another mode while searching | `409 matchmaking.already_queued` |
| The app crashes or loses connection | The ticket expires in 15 s, and the player stops being matched |
| Cancelling just as an opponent is found | One of the two wins; if it was the match, `409 matchmaking.already_matched` |

**5. Decide on a snapshot, claim atomically.** The pairing is a pure function over a snapshot of the queue: easy to
read, and tested without Redis. Each pair is then claimed by a Lua script that takes *both* tickets or neither, and
only if they are still the same searches. That claim is what prevents matching anyone twice. All instances tick, and
a short lock lets one work per interval, but only to avoid wasted effort: the tests pair from two instances without it.

**6. Claim in Redis, then save the duel in Postgres.** The two cannot be one transaction, so each failure in between
has an answer:
- *The save fails:* both tickets go back to the queue with their original arrival time.
- *The instance dies after the claim:* the claim lapses after 10 s and the players can search again. Until then they
  see "searching".
- *Redis loses the tickets after the save:* joining and polling also ask Postgres for a duel to start, and find it.

**7. Settling reads, it is not called.** A step on the same tick looks for open duels where both match sessions are
finished or out of time, and writes the result and both ratings in one transaction. Submitting a score did not change
and did not get slower, and a crash between the last score and the settlement loses nothing. Optimistic concurrency
(`xmin`) on the duel, its players and the ratings means that a duel is settled once, and that two duels of one player
settled together both count.

**8. Push for speed, poll for truth.** `/hubs/lobby` sends `MatchFound` and `DuelSettled` to the player on whichever
instance they are. Both are best effort; the ticket and the duel say the same when polled, and polling is also what
keeps a search alive.

## Consequences

- Without Redis, nobody can queue (`503 matchmaking.unavailable`), but duels already created are still played and
  settled, because everything about them is in Postgres.
- A player who vanishes can still be matched for up to 15 s. Their opponent then plays for an uncontested win.
- If a player abandons a run half way, the result waits until that match expires (the mode's maximum duration, up to an
  hour in `endless-run`). They can both keep playing other duels meanwhile. A "give up" endpoint would shorten this.
- Two friends searching at a quiet hour can meet on purpose and trade wins. Limiting repeated opponents, and looking
  for pairs that keep meeting, are the next steps if ratings ever decide prizes.
- Pairing is one mode at a time on one instance, up to 2,000 waiting players per mode and round, one insert per duel.
  Far larger queues would batch the inserts and spread modes over instances.
- The Unity SDK does not cover matchmaking yet. It ignores hub messages it does not know, so existing builds are
  unaffected.
- Browser games may now call the API with `DELETE` (CORS), to cancel a search.
