// Shared helpers: a thin game client for the Liveforge API, written the way a Unity client would behave.
import http from 'k6/http';
import { check } from 'k6';
import { hmac } from 'k6/crypto';
import encoding from 'k6/encoding';

export const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';

const json = { 'Content-Type': 'application/json' };

export function randomBetween(min, max) {
  return min + Math.random() * (max - min);
}

export function uuid() {
  // RFC 4122 v4, good enough for device ids and idempotency keys.
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0;
    return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16);
  });
}

/** Signs in as a new guest (a fresh install) and returns an authenticated client. */
export function newGuest() {
  const res = http.post(`${BASE_URL}/api/v1/auth/guest`, JSON.stringify({ deviceId: `perf-${uuid()}` }), {
    headers: json,
    tags: { name: 'POST /auth/guest' },
  });
  if (!check(res, { 'guest created': (r) => r.status === 201 })) {
    return null;
  }
  const session = res.json();
  return new Client(session.tokens.accessToken, session.tokens.playerId);
}

export class Client {
  constructor(accessToken, playerId) {
    this.accessToken = accessToken;
    this.headers = { ...json, Authorization: `Bearer ${accessToken}` };
    this.playerId = playerId;
  }

  get(path, name, params = {}) {
    return http.get(`${BASE_URL}${path}`, { headers: this.headers, tags: { name }, ...params });
  }

  post(path, body, name, params = {}) {
    const headers = { ...this.headers, ...(params.headers || {}) };
    return http.post(`${BASE_URL}${path}`, JSON.stringify(body), { ...params, headers, tags: { name } });
  }
}

/**
 * HMAC-SHA256 of "{matchId:N}:{score}" with the match's signing key, URL-safe Base64 without padding:
 * the same format the server verifies (MatchSignature.cs).
 */
export function signResult(match, score) {
  const key = encoding.b64decode(match.signingKey, 'rawurl');
  const message = `${match.matchId.replaceAll('-', '')}:${score}`;
  return hmac('sha256', key, message, 'base64rawurl');
}
