# 0002. Clean Architecture with feature slices, no mediator library

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

The backend has several independent capabilities (accounts, leaderboards, score submission, economy, real-time)
that share infrastructure (Postgres, Redis) but must keep their business rules testable without it. The rules that
matter most (no double spending, score plausibility, season closing) are domain logic and should not be entangled
with EF Core or HTTP.

## Decision

- Four layers with dependencies pointing inwards: **Api → Infrastructure → Application → Domain**.
  - `Domain`: entities, value objects and invariants. No framework dependencies.
  - `Application`: use cases (`SubmitScore`, `Purchase`, `ClaimDailyReward`...) and the ports they need
    (repositories, clock, leaderboard store). No EF Core, ASP.NET Core or Redis.
  - `Infrastructure`: EF Core, Redis and other adapters that implement Application ports.
  - `Api`: Minimal API endpoints, authentication, rate limiting, SignalR hubs. Composition root.
- Inside `Application` and `Api`, code is organised **by feature** (`Accounts/`, `Leaderboards/`, `Economy/`)
  rather than by technical type, so each capability is a vertical slice.
- Use cases are plain classes injected into endpoints. **No MediatR**: since 2025 it requires a commercial
  licence for many companies, and for this codebase it would add indirection without solving a real problem.
  Cross-cutting concerns (validation, logging, tracing) are handled by endpoint filters and OpenTelemetry.
- The dependency rule is **enforced by architecture tests** (`tests/Liveforge.ArchitectureTests`), not by convention.

## Consequences

- Domain rules are unit-testable in milliseconds, with no containers.
- Adding a feature touches one folder per layer, which keeps PRs small and reviewable.
- There is some ceremony (ports and adapters) compared to a single-project API; this is accepted because the
  project's purpose is to demonstrate production-grade boundaries.
