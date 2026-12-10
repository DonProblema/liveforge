# 0008. Virtual economy: idempotent purchases, optimistic concurrency and a ledger

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

A game economy fails in ways players notice immediately, and some of them cost money:

- **Double charge:** the client times out on a slow network and retries. The player pays twice for one item.
- **Double spend:** two purchases race on the same balance. Both read 1,000 coins, both succeed, and the player
  ends up with two 800-coin items, or a negative balance.
- **Unexplainable balances:** support gets "my coins disappeared" and there is no record of what happened.

Each needs its own defence; none of them covers the others.

## Decision

**1. Idempotency keys for retries.** `POST /store/purchases` requires an `Idempotency-Key` header (a client UUID per
purchase intent). The `purchases` table has a **unique index on (player_id, idempotency_key)**, and each purchase row
stores the full receipt.
- Same key, same offer → the original receipt is returned (`Idempotent-Replayed: true`); nothing is charged.
- Same key, different offer → `422 economy.idempotency_key_reused`, because the client has a bug.
- Two copies of a request racing each other → one insert wins; the other hits the unique index, discards its
  changes and replays the winner. The guarantee holds in the database, not in a cache that can be lost.
- Keys never expire, because the purchase is a record we keep anyway. No Redis-based idempotency store with a TTL is
  needed.

**2. Optimistic concurrency for racing purchases.** The wallet row is updated with a check on Postgres' `xmin`.
When two different purchases race, the second `UPDATE` matches no row. The handler then discards its tracked
changes, re-reads the wallet and tries again (up to 3 attempts), and so sees the real balance. Under sustained
contention it returns `409 economy.concurrent_update`, which is safe to retry with the same key. Optimistic beats
pessimistic (`SELECT … FOR UPDATE`) here: conflicts on one player's wallet are rare, and nothing holds a row lock
across round trips.

**3. One transaction per purchase.** The debit, ledger entry, inventory change and purchase record are saved in a
single `SaveChanges` (one transaction). There is no state where coins were taken but the item was not granted.

**4. An append-only ledger.** The balance only changes through domain methods that return the matching
`LedgerEntry`, with the amount, the balance after it, the reason and a reference (the purchase id). Entries are
ordered by a database **identity sequence**: timestamps and UUIDv7 ids cannot order two entries from the same
millisecond. For every wallet, the sum of the entries equals the balance, and the tests assert it. The ledger
answers support questions and enables reconciliation jobs.

**5. Constraints as the last line of defence.** `CHECK (balance >= 0)` on wallets and `CHECK (quantity >= 0)` on
inventory. If an application bug ever tried to overspend, the database would refuse it.

Other details:
- Wallets open lazily on first use, together with their **welcome grant**, in one `INSERT … ON CONFLICT DO NOTHING`
  statement with a CTE. Concurrent first requests open the wallet once and write the grant once.
- **Price is copied into the purchase**, so later catalog changes do not rewrite history.
- The catalog (store offers) is data, seeded today and managed from the admin panel later. Items can be capped
  (`maxOwned = 1` for cosmetics); racing purchases of a capped item grant it once, because both touch the wallet and
  the retry sees the item already owned.
- Soft currency only. Premium currency bought with real money needs app-store receipt validation and refund handling,
  which is out of scope.
- Purchases are rate limited per player (Redis GCRA, as in ADR-0007).

## Consequences

- Retries, double taps and concurrent requests cannot charge twice or overspend. Integration tests prove it with
  real concurrency against Postgres: ten concurrent purchases with a 1,000-coin balance and 300-coin items succeed
  exactly three times.
- Every coin is accounted for in the ledger.
- Contention on a single wallet is retried in the application. That is fine for one player's purchases. A wallet
  written by many writers at once (for example a clan treasury) would need a different design, such as
  ledger-only appends with periodic balance snapshots.
- The ledger grows without bound. Partitioning by time, or archiving old entries, is a later concern.
