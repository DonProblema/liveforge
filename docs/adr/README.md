# Architecture Decision Records

Each significant technical decision is recorded as a short ADR using the
[Michael Nygard format](https://cognitect.com/blog/2011/11/15/documenting-architecture-decisions):
context, decision, consequences. ADRs are immutable once accepted; a later ADR can supersede an earlier one.

| # | Title | Status |
|---|-------|--------|
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Accepted |
| [0002](0002-clean-architecture-with-feature-slices.md) | Clean Architecture with feature slices, no mediator library | Accepted |
| [0003](0003-dotnet-10-lts-and-aspire.md) | .NET 10 LTS, Aspire for local orchestration | Accepted |
| [0004](0004-authentication-and-sessions.md) | Authentication: ES256 access tokens and rotating refresh tokens | Accepted |
| [0005](0005-guest-accounts-with-device-secrets.md) | Guest accounts with device secrets | Accepted |
| [0006](0006-leaderboards-postgres-truth-redis-projection.md) | Leaderboards: Postgres as source of truth, Redis as a rebuildable projection | Accepted |
| [0007](0007-server-validated-score-submission.md) | Server-validated score submission, and what it cannot prevent | Accepted |
| [0008](0008-virtual-economy-without-double-spending.md) | Virtual economy: idempotent purchases, optimistic concurrency and a ledger | Accepted |
| [0009](0009-deployment-on-azure-container-apps.md) | Deployment on Azure Container Apps | Accepted |
| [0010](0010-live-leaderboards-with-signalr.md) | Live leaderboards with SignalR and a Redis backplane | Accepted |
| [0011](0011-rewards-daily-streaks-and-season-prizes.md) | Rewards: daily streaks and season prizes, granted exactly once | Accepted |
| [0012](0012-lobby-presence-in-redis.md) | Lobby presence: Redis entries renewed by heartbeat, one broadcast per interval | Accepted |
| [0013](0013-unity-client-sdk.md) | Unity client SDK: one C# core, tested in .NET, with pluggable platform seams | Accepted |
| [0014](0014-matchmaking-with-a-redis-queue.md) | Matchmaking: score duels, Elo ratings and a Redis queue | Accepted |
| [0015](0015-giving-up-a-duel.md) | Giving up a duel | Accepted |
| [0016](0016-a-demo-that-sleeps.md) | A public demo that costs nothing while nobody looks | Accepted |
