import assert from "node:assert/strict";
import { createHmac } from "node:crypto";
import { test } from "node:test";
import { cheat, payTwice, playRun } from "../public/js/attempts.js";

const MATCH = { matchId: "019b0000-1111-7222-8333-444455556666", signingKey: Buffer.alloc(32, 7).toString("base64url"), minDurationSeconds: 5 };
const signatureFor = (score) =>
  createHmac("sha256", Buffer.alloc(32, 7)).update(`${MATCH.matchId.replaceAll("-", "")}:${score}`).digest("base64url");
const answer = (status, body, extra = {}) => ({ status, ok: status < 300, code: status < 300 ? null : body.code, body, ...extra });

/** Answers in order and remembers what it was asked. */
function scripted(...answers) {
  const calls = [];
  const next = (method) => (path, ...rest) => {
    const [body, , headers] = method === "POST" ? rest : [];
    calls.push({ method, path, body, headers });
    return Promise.resolve(answers.shift());
  };
  return { calls, get: next("GET"), post: next("POST") };
}

test("a run lasts longer than the server's minimum and sends a score signed with the match key", async () => {
  const api = scripted(answer(201, MATCH), answer(200, { isPersonalBest: true, rank: 3, bestScore: 900 }));
  let waited;

  const result = await playRun(api, { random: () => 0.5, wait: async (ms) => { waited = ms; } });

  assert.equal(waited, 6_000);
  assert.deepEqual(api.calls[1].body, { score: 900, signature: signatureFor(900) });
  assert.equal(result.verdict, "accepted");
  assert.match(result.text, /number 3/);
});

test("a run that does not beat your best says so", async () => {
  const api = scripted(answer(201, MATCH), answer(200, { isPersonalBest: false, rank: 2, bestScore: 5000 }));

  const { text } = await playRun(api, { wait: async () => {} });

  assert.match(text, /best is still 5,000, number 2/);
});

test("too many runs in a row are explained, with the wait the server asked for", async () => {
  const { verdict, text } = await playRun(scripted(answer(429, {}, { retryAfter: 3 })));

  assert.equal(verdict, "blocked");
  assert.match(text, /3 seconds/);
});

test("cheating sends one wrong signature and one right signature on an impossible score", async () => {
  const api = scripted(answer(201, MATCH), answer(422, { code: "matches.invalid_signature" }), answer(422, { code: "matches.too_short" }));

  const { verdict } = await cheat(api);

  assert.equal(verdict, "refused");
  assert.deepEqual(api.calls.slice(1).map((call) => call.body), [
    { score: 999_999, signature: signatureFor(1_200) },
    { score: 999_999, signature: signatureFor(999_999) },
  ]);
});

test("a cheat that worked is never reported as refused", async () => {
  const api = scripted(answer(201, MATCH), answer(422, { code: "matches.invalid_signature" }), answer(200, {}));

  const { verdict, text } = await cheat(api);

  assert.equal(verdict, "accepted");
  assert.match(text, /bug/);
});

test("an answer that is not a refusal of the cheat is not counted as one", async () => {
  const api = scripted(answer(201, MATCH), answer(429, {}, { retryAfter: 9 }), answer(422, { code: "matches.too_short" }));

  assert.equal((await cheat(api)).verdict, "blocked");
});

const coins = (balance) => answer(200, [{ currency: "Coins", balance }]);

test("paying twice repeats the same purchase under the same key", async () => {
  const api = scripted(coins(1000), answer(201, { price: 150 }), answer(200, { price: 150 }, { replayed: true }), coins(850));

  const { verdict, text } = await payTwice(api, { newKey: () => "key-1" });

  assert.equal(verdict, "accepted");
  assert.match(text, /1,000 coins became 850/);
  const [first, second] = api.calls.filter((call) => call.method === "POST");
  assert.deepEqual(first, second);
  assert.equal(first.headers["Idempotency-Key"], "key-1");
});

test("a double charge is never reported as a success", async () => {
  const api = scripted(coins(1000), answer(201, { price: 150 }), answer(201, { price: 150 }), coins(700));

  assert.equal((await payTwice(api)).verdict, "refused");
});

test("running out of coins points at a new guest", async () => {
  const { verdict, text } = await payTwice(scripted(coins(100), answer(409, { code: "economy.insufficient_funds" })));

  assert.equal(verdict, "blocked");
  assert.match(text, /new guest/);
});
