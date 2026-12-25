# 0015. Giving up a duel

- **Status:** Accepted
- **Date:** 2026-12-24

## Context

Duels ([ADR-0014](0014-matchmaking-with-a-redis-queue.md)) are settled when neither player can change the outcome any
more. If one of them starts a run and leaves it, that moment is the expiry of their match: up to an hour in
`endless-run`. The opponent has finished and is left looking at a duel without a result, although the one who left
knows perfectly well that they are not coming back.

## Decision

**1. A player can give up:** `POST /duels/{id}/forfeit`, before or after starting, until their own part is over. It
records `forfeited_at` on their side of the duel, and the settlement job, which runs every second, treats that side as
finished without a score. If the opponent has already posted theirs, both hear the result within about a second.

**2. Giving up is a loss, rated like any other.** Leaving, not showing up and pressing the button cost the same, so
there is nothing to gain by choosing one over another. A free way out would let players dodge strong opponents.

**3. The opponent still has to post a score to win.** The duel tells them that the other side gave up, and any accepted
score beats it. Winning outright would make trading wins as easy as joining the queue and pressing a button. If both
give up, there is no contest and no rating moves.

**4. It is final and safe to repeat.** Giving up twice, or retrying after a timeout, returns the duel. A player who
gave up cannot start (`409 duels.forfeited`), and a result that arrives at the same moment does not bring the duel
back, though it still counts for the leaderboard: the run was real. Once a player has posted a score there is nothing
to give up (`409 duels.nothing_to_forfeit`). The same `xmin` check that guards starting and settling resolves races.

**5. It frees the player at once.** Somebody who gives up before starting can search again immediately, without waiting
for the start deadline.

## Consequences

- **This only helps when the player says so.** If the app is closed, crashes or loses connection during a run, nothing
  is sent, and the duel still waits until that match expires. A client should call it when the player leaves a run
  from the menu. Covering the rest means deciding when silence is abandonment: presence
  ([ADR-0012](0012-lobby-presence-in-redis.md)) already knows who is connected, but a player in a tunnel would lose a
  run they are still playing.
- No push tells the opponent about the forfeit itself, only `DuelSettled` once there is a result. They see it when they
  read the duel.
