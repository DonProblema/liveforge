# 0004. Authentication: ES256 access tokens and rotating refresh tokens

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

Game clients stay signed in for weeks, call the API at high frequency (scores, store, leaderboards) and run on
devices we don't control, where tokens can be extracted. We need authentication that is:

- cheap to validate on every request (no database round trip),
- revocable when a device is compromised,
- verifiable by other services in the future (e.g. a dedicated game server) without sharing secrets.

## Decision

**Short-lived access tokens + long-lived rotating refresh tokens.**

| Concern | Decision |
|---------|----------|
| Access token | JWT, **ES256**, 15 minutes. Claims: `sub` (player id), `name`, `sid` (session id), `jti`. Validated in memory. |
| Signing key | EC P-256 private key from configuration/secret store. The public key is published at `/.well-known/jwks.json` with a `kid`, so services can validate tokens and keys can be rotated. Outside Development/Testing the API **refuses to start** without a key. |
| Refresh token | 256 random bits, opaque, 30 days. Stored as a **SHA-256 hash** only. |
| Rotation | Every refresh retires the presented token and issues a new one in the same **family** (one family = one login session on one device). |
| Reuse detection | Presenting a retired token revokes the **whole family**: either the client or an attacker holds a copy, and we cannot tell which. Other sessions of the same player are unaffected. |
| Races | Rotation uses optimistic concurrency on Postgres' `xmin`: if two requests rotate the same token, exactly one wins. |
| Passwords | ASP.NET Core Identity's `PasswordHasher` (PBKDF2-HMAC-SHA512, 100k iterations, versioned format with transparent rehash), **without** the rest of Identity (stores, cookies, UI). Length-based policy (8–128 chars), per NIST SP 800-63B. |
| Login errors | Same error and similar timing for "unknown email" and "wrong password" (a dummy hash is verified for unknown emails). |
| Brute force | Fixed-window rate limit per client IP on `/auth/*` (default 10/min). |

### Alternatives considered

- **HS256 (shared secret).** Simpler, but every service that validates tokens must hold the secret that can also
  *mint* them. ES256 separates "can verify" from "can sign" at almost no cost.
- **Opaque access tokens / server sessions.** Instantly revocable, but every request costs a lookup. At game-API
  request rates, a 15-minute JWT plus revocable refresh tokens is the usual trade-off.
- **Full ASP.NET Core Identity.** Brings user/role stores, cookie auth and UI pages that a game backend does not
  use, and shapes the schema around them.

## Consequences

- Validating a request needs no I/O; revoking a session takes effect within one access-token lifetime (≤ 15 min).
- A database leak exposes no usable refresh tokens and only slow-to-crack password hashes.

### Known limitations (deliberate, revisit when needed)

- **Lost refresh responses.** If a client refreshes and the response is lost (mobile network), its retry presents
  a retired token and the session is revoked as a reuse: the player must log in again. A short grace window for the
  immediately previous token would fix this at the cost of a slightly weaker reuse signal.
- **Registration reveals whether an email exists** (`409 accounts.email_taken`). Hiding it would require an
  email-verification flow; rate limiting reduces enumeration in the meantime.
- **The auth rate limiter is in-memory and per instance**, and keyed on the connection's IP. Behind a load
  balancer it needs forwarded-headers configuration (deployment ADR), and its limits multiply by the number of
  instances. The per-player score-submission limiter will be Redis-backed.
- Access tokens cannot be revoked individually before they expire.
