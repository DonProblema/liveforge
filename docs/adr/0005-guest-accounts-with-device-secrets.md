# 0005. Guest accounts with device secrets

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

Most mobile and casual players will not fill in a sign-up form before their first match. Games therefore let
people play as **guests** and ask them to create a real account later, typically when there is something to lose
(progress, purchases).

The obvious implementation, "the device id is the account", is insecure: device ids are often derived from hardware
or install ids, appear in logs and analytics, and can be guessed or copied. Whoever presents a device id would own
that player's account.

## Decision

- `POST /auth/guest` with a client-generated **device id**.
  - **Unknown device, no secret** → create a guest player (`Guest-123456`) and a `DeviceCredential`, and return
    `201` with tokens plus a random 256-bit **device secret**. This is the only time the secret is sent.
  - **Known device + correct secret** → `200` with a new session.
  - **Known device without the secret / wrong secret**, or **unknown device with a secret** → `401`, one error code
    for all cases (`accounts.invalid_device_credentials`).
- Only a SHA-256 hash of the secret is stored, and it is compared in constant time. A fast hash is fine because the
  secret is 256 random bits, not a human-chosen password.
- A unique index on `device_id` makes concurrent first sign-ins from one device create exactly one guest; the losers
  get `409`.
- `POST /auth/link` (authenticated) adds email and password to a guest. The **player id does not change**, so
  everything keyed by it (scores, wallet, inventory) stays with the player, and the device credential keeps working.
- `LastUsedAt` is tracked per device credential so abandoned guest accounts can be cleaned up later.

## Consequences

- Players start playing with zero friction, and a leaked device id is not enough to take over an account.
- **A guest who loses the device secret (reinstall, cleared storage) loses the account.** This is inherent to
  guest accounts without any other credential; it is why clients should prompt guests to link an account, and it
  is the same trade-off major mobile games make.
- Storing the secret securely on the device is the client's job (Keychain/Keystore; `PlayerPrefs` is not
  secure storage). The Unity sample will show this.
- Platform sign-in (Game Center, Google Play Games, Steam) would be added as additional credential types linked to
  the same player, following the same pattern.
