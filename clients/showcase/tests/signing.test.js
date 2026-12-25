import assert from "node:assert/strict";
import { createHmac } from "node:crypto";
import { test } from "node:test";
import { fromBase64Url, signScore, toBase64Url } from "../public/js/signing.js";

// Same vector as the server's MatchSignatureTests: a key of 32 zero bytes and score 42.
test("signs the match id without dashes and the score", async () => {
  const matchId = "019B0000-1111-7222-8333-444455556666";
  const expected = createHmac("sha256", Buffer.alloc(32)).update("019b0000111172228333444455556666:42").digest("base64url");

  assert.equal(await signScore(toBase64Url(new Uint8Array(32)), matchId, 42), expected);
});

test("base64url survives the characters base64 would escape", () => {
  const bytes = Uint8Array.from([251, 255, 190, 63, 0]);

  assert.equal(toBase64Url(bytes), Buffer.from(bytes).toString("base64url"));
  assert.deepEqual(fromBase64Url(toBase64Url(bytes)), bytes);
});
