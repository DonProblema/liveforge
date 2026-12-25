# Architecture

## System context

```mermaid
flowchart LR
    client["Game client<br/>(Unity)"] -->|HTTPS / JSON| api
    client <-->|WebSocket<br/>SignalR| api
    admin["Admin panel"] -->|HTTPS| api

    subgraph liveforge["Liveforge"]
        api["Liveforge.Api<br/>(stateless, N instances)"]
    end

    api -->|"source of truth<br/>(EF Core)"| pg[("PostgreSQL")]
    api -->|"rankings, rate limits,<br/>cache, SignalR backplane"| redis[("Redis")]
    api -->|OTLP| otel["OpenTelemetry collector /<br/>Aspire dashboard"]
```

**PostgreSQL is the system of record.** Redis only holds data that can be rebuilt from Postgres (leaderboard sorted
sets, caches) or that is ephemeral by nature (rate-limit counters, presence, the matchmaking queue). Losing Redis degrades latency and pauses
matchmaking, never correctness.

## Layers

```mermaid
flowchart TB
    Api["Liveforge.Api<br/>endpoints · auth · rate limiting · hubs"]
    Infra["Liveforge.Infrastructure<br/>EF Core · Redis adapters"]
    App["Liveforge.Application<br/>use cases · ports"]
    Domain["Liveforge.Domain<br/>entities · invariants"]

    Api --> Infra --> App --> Domain
    Api --> App
```

Dependencies point inwards and are enforced by `tests/Liveforge.ArchitectureTests`. See
[ADR-0002](adr/0002-clean-architecture-with-feature-slices.md).
