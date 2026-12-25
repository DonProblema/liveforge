// What each lane does, step by step, with no knowledge of the page. Each returns how it ended:
// { verdict: "accepted" | "refused" | "blocked", text }. "refused" is the good ending for a cheat;
// "blocked" means the attempt could not be made (too many tries, no coins left).

import { LEADERBOARD, OFFER_SKU } from "./config.js";
import { signScore } from "./signing.js";

const number = new Intl.NumberFormat("en-US");
export const format = (value) => number.format(value);

const EXTRA_SECONDS = 1;
const IMPOSSIBLE_SCORE = 999_999;

/** Plays for as long as the server says a run must last, at a speed a person could reach. */
export async function playRun(api, { onProgress = () => {}, wait = realWait, random = Math.random } = {}) {
  const start = await startMatch(api, "The server opens the match, starts its own clock and hands out a key for this match only.");
  if (!start.ok) {
    return blocked(start);
  }

  const { matchId, signingKey, minDurationSeconds } = start.body;
  const seconds = minDurationSeconds + EXTRA_SECONDS;
  const pointsPerSecond = 60 + random() * 180;
  const score = Math.round(seconds * pointsPerSecond);
  await wait(seconds * 1000, (fraction) => onProgress(fraction, Math.round(score * fraction)));

  const result = await submit(api, matchId, score, await signScore(signingKey, matchId, score),
    `Score ${format(score)}, signed with the match key. The server checks the signature, its clock and the points per second.`);
  if (!result.ok) {
    return blocked(result);
  }

  const { isPersonalBest, bestScore, rank } = result.body;
  return {
    verdict: "accepted",
    score,
    text: isPersonalBest
      ? `${format(score)} points accepted. You are number ${rank} in the ranking.`
      : `${format(score)} points accepted. Your best is still ${format(bestScore)}, number ${rank} in the ranking.`,
  };
}

/** Two cheats on one match: a score changed after signing, and a properly signed score nobody could reach. */
export async function cheat(api) {
  const start = await startMatch(api, "A normal match, so the cheat starts from a valid key.");
  if (!start.ok) {
    return blocked(start);
  }

  const { matchId, signingKey } = start.body;
  const honest = await signScore(signingKey, matchId, 1_200);
  const tampered = await submit(api, matchId, IMPOSSIBLE_SCORE, honest,
    `First cheat: signs 1,200 and sends ${format(IMPOSSIBLE_SCORE)}. The signature belongs to another number.`);

  const forged = await submit(api, matchId, IMPOSSIBLE_SCORE, await signScore(signingKey, matchId, IMPOSSIBLE_SCORE),
    `Second cheat: signs ${format(IMPOSSIBLE_SCORE)} correctly, a moment after starting. The server's own clock gives it away.`);

  if (tampered.ok || forged.ok) {
    return { verdict: "accepted", text: "A cheat got through. That is a bug, and I would like to hear about it." };
  }
  for (const attempt of [tampered, forged]) {
    if (attempt.status !== 422) {
      return blocked(attempt);
    }
  }
  return { verdict: "refused", text: "Refused both times. The ranking did not move, and that match is closed." };
}

/** The same purchase, twice, with the same key: what a phone does when the first answer never arrives. */
export async function payTwice(api, { onBalance = () => {}, newKey = () => crypto.randomUUID() } = {}) {
  const before = await balance(api, "Coins before buying.");
  if (!before.ok) {
    return blocked(before);
  }
  onBalance(before.coins);

  const headers = { "Idempotency-Key": newKey() };
  const purchase = { sku: OFFER_SKU };
  const first = await api.post("/api/v1/store/purchases", purchase, "Buys 3 revive tokens. The request carries a key that names this purchase.", headers);
  if (!first.ok) {
    return blocked(first);
  }
  const second = await api.post("/api/v1/store/purchases", purchase, "The same request again, same key. The server recognises it and returns the first receipt.", headers);
  if (!second.ok) {
    return blocked(second);
  }

  const after = await balance(api, "Coins after both requests.");
  if (!after.ok) {
    return blocked(after);
  }
  onBalance(after.coins);

  const spent = before.coins - after.coins;
  const once = second.replayed && spent === first.body.price;
  return once
    ? { verdict: "accepted", replayed: true, text: `Sent twice, charged once: ${format(before.coins)} coins became ${format(after.coins)}.` }
    : { verdict: "refused", text: `Expected to pay ${format(first.body.price)} coins and paid ${format(spent)}. If you bought from another tab just now, that explains it.` };
}

export async function balance(api, note) {
  const wallet = await api.get("/api/v1/players/me/wallet", note);
  wallet.coins = wallet.ok ? (wallet.body.find((entry) => entry.currency === "Coins")?.balance ?? 0) : null;
  return wallet;
}

const startMatch = (api, note) => api.post("/api/v1/matches", { leaderboard: LEADERBOARD }, note);

const submit = (api, matchId, score, signature, note) =>
  api.post(`/api/v1/matches/${matchId}/result`, { score, signature }, note);

function blocked(exchange) {
  return { verdict: "blocked", text: explain(exchange) };
}

export function explain(exchange) {
  if (exchange.status === 429) {
    return `That was too many tries in a row, so the server asked to slow down. Try again in ${exchange.retryAfter ?? 60} seconds.`;
  }
  if (exchange.code === "economy.insufficient_funds") {
    return "This guest is out of coins, and the server will not sell on credit. Start over as a new guest to get more.";
  }
  return `The server answered ${exchange.status}: ${exchange.body?.detail ?? exchange.body?.title ?? "no explanation"}`;
}

function realWait(ms, onTick) {
  return new Promise((resolve) => {
    const startedAt = performance.now();
    const timer = setInterval(() => {
      const fraction = Math.min((performance.now() - startedAt) / ms, 1);
      onTick(fraction);
      if (fraction === 1) {
        clearInterval(timer);
        resolve();
      }
    }, 50);
  });
}
