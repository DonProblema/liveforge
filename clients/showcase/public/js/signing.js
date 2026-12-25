// A result is signed with the key the server gave this match: Base64Url(HMAC-SHA256(key, "{matchId:N}:{score}")).
// The format is documented in docs/adr/0007 and checked by the server's own MatchSignatureTests.

export async function signScore(signingKey, matchId, score) {
  const key = await crypto.subtle.importKey("raw", fromBase64Url(signingKey), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const message = new TextEncoder().encode(`${matchId.replaceAll("-", "").toLowerCase()}:${score}`);
  return toBase64Url(new Uint8Array(await crypto.subtle.sign("HMAC", key, message)));
}

export function fromBase64Url(text) {
  const binary = atob(text.replaceAll("-", "+").replaceAll("_", "/"));
  return Uint8Array.from(binary, (char) => char.charCodeAt(0));
}

export function toBase64Url(bytes) {
  return btoa(String.fromCharCode(...bytes)).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");
}
