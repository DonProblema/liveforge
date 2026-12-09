# 0003. .NET 10 LTS, Aspire for local orchestration

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

.NET 11 (STS) shipped in November 2026; .NET 10 is the current LTS, supported until November 2028.
Live-service backends are long-lived and studios typically standardise on LTS releases.
Locally the API needs Postgres and Redis, and we want traces, metrics and logs visible from day one.

## Decision

- Target **`net10.0`**, with framework packages pinned to the 10.0.x train. Dependabot ignores their major updates;
  moving to the next LTS will be a deliberate change with its own ADR.
- Use **Aspire** (AppHost + ServiceDefaults) to run the API, Postgres and Redis with one command and to get the
  Aspire dashboard (OpenTelemetry traces, metrics, structured logs) for free. Aspire is a dev-time orchestrator:
  production deployment does not depend on it.
- Run tests on **Microsoft.Testing.Platform**, the default test runner in the .NET 10 SDK.
- Ship the API as a **chiseled, non-root container** built by the SDK (`dotnet publish /t:PublishContainer`),
  with no Dockerfile to maintain.

## Consequences

- One command (`dotnet run --project src/Liveforge.AppHost`) starts the full system for reviewers.
- Docker is required to run the system and the integration tests locally.
- The chiseled image has no shell, so debugging inside the container requires `docker debug` or an
  ephemeral debug container. This is an intentional security trade-off.
