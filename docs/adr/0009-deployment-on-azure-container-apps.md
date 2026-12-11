# 0009. Deployment on Azure Container Apps

- **Status:** Accepted
- **Date:** 2026-12-11

## Context

Liveforge has to run as more than one instance: to survive a replica dying, and because the load tests
([docs/performance.md](../performance.md)) show that one instance's ceiling is CPU. Several things that are invisible
on a laptop decide whether that works:

- **Shared signing key.** Each instance generating its own key would reject the tokens of every other instance. Losing
  the key would log everybody out.
- **Real client IPs.** Behind a load balancer every request seems to come from the proxy. The per-IP auth rate limit
  would then be one bucket shared by every player.
- **Schema changes vs. rolling deploys.** For a while, old and new code run against the same database.
- **Secrets.** Database and Redis credentials, and the signing key, must not live in the repository, the template,
  the CI logs or a container's command line.

The target is a small, mostly idle demo that must still be built the way a production service would be.

## Decision

**1. Azure Container Apps, one environment, infrastructure as Bicep.**
- Container Apps runs containers with HTTP autoscaling (including to zero), managed TLS ingress, revisions and jobs,
  without operating Kubernetes. AKS would add a cluster to run and pay for with no benefit at this size.
- Everything is in [`infra/`](../../infra), split by lifetime:
  - `platform.bicep`: network, Postgres, Redis, Key Vault, identity and environment. Rarely changes.
  - `migrations-job.bicep`: the migrations job, updated on every release.
  - `api.bicep`: the API app, updated on every release.

**2. Private network.**
- Postgres Flexible Server uses private access: it is injected into a delegated subnet, with public access disabled.
- Azure Managed Redis sits behind a private endpoint. Azure Cache for Redis is being retired; Managed Redis replaces
  it.
- The Container Apps environment is in the same virtual network. Only the API's ingress is public.

**3. Secrets in Key Vault, read by a managed identity.**
- A user-assigned identity has *Key Vault Secrets User* on the vault and nothing else. The app and the job read their
  secrets through Container Apps' Key Vault references.
- The connection strings are written to the vault by the Bicep modules that create Postgres and Redis, so they never
  appear in an output or a log.
- The migrations job receives its connection string as an environment variable, not as a `--connection` argument,
  which would be visible in the job's definition. The bundle reads the same variable as the API.

**4. One JWT signing key, created once.**
- The deploy workflow generates an EC P-256 key with openssl the first time and stores it in Key Vault. Later deploys
  keep it.
- Every replica reads the same key, so any replica validates any token, and tokens survive deploys.
- In Production the API refuses to start without a configured key (ADR-0004), so a missing key is a failed
  deployment, not a silent logout.

**5. Migrations as a deploy step, before the new code.**
- A Container Apps *job* runs the EF Core migrations bundle (`deploy/migrator`). The workflow waits for it to succeed
  before it deploys the new API revision. If it fails, the API is not touched.
- API instances never migrate on start-up. Replicas starting together would race, and a slow migration would fail
  health probes.
- Old code keeps running against the new schema until the new revision takes over, so migrations must be backwards
  compatible: **expand, deploy, then contract in a later release** (add a column, start using it, drop the old one
  afterwards).
- EF Core takes a database lock while migrating, so even an accidental second run waits instead of colliding.

**6. Trust the ingress, and only the ingress, for the client IP.**
- With `ForwardedHeaders:Enabled` the API takes the client IP from `X-Forwarded-For`, using only the last hop: the one
  the ingress appended. Addresses a client puts in front are ignored.
- The setting is off by default. An API reached without a proxy must not trust the header, or a client could choose
  its own IP and dodge the rate limit.

**7. Probes check the process; dependencies are monitored, not probed.**
- Startup, liveness and readiness all use `/alive`. `/health`, which also checks Postgres and Redis, is for monitoring.
- As a readiness probe, an outage of a shared dependency would take *every* replica out of rotation at once. A
  degraded API (the rate limiter fails open, rankings rebuild from Postgres) would become an unreachable one.

**8. Scaling.**
- Replicas scale on in-flight HTTP requests, 100 per replica by default, from 0 to 3.
- Postgres B1ms allows 50 connections. With 12 per replica, 3 replicas use 36 and leave room for the migrations job
  and administration. **Pool size × max replicas must stay under the server's limit**; both are template parameters.
- The cross-instance state already lives in shared stores: the per-player rate limits are in Redis (GCRA) and the
  caches are short-lived per-instance copies of rarely changing data. More replicas need no code change.

**9. Deployment from GitHub Actions with OIDC.**
- `deploy.yml` (manual, behind a `production` environment) signs in to Azure with a federated credential. No Azure
  credential is stored in GitHub.
- It deploys images CI already built and tested for that commit, both tagged with the git SHA:
  `liveforge-api:<sha>` and `liveforge-migrator:<sha>`.
- After the rollout, it checks the live API with a smoke request.

## Consequences

- One manual setup step remains outside the template: creating the deployment identity, its federated credential and
  its roles. It needs a tenant administrator once. [docs/deployment.md](../deployment.md) lists the steps.
- **The Postgres administrator password is the one stored secret** (a GitHub environment secret, copied into Key
  Vault on each deploy). The API also connects as that administrator. Follow-up: Microsoft Entra authentication for
  Postgres and Redis with the managed identity, plus a least-privilege application role. That removes both the
  passwords and the access keys. It needs a token provider in Npgsql and in the Redis client.
- Scale-to-zero makes the demo cheap, but the first request after idle waits for a cold start. Set `minReplicas: 1`
  where that matters.
- Fixed costs remain while idle: Postgres B1ms and the smallest Managed Redis. Container Apps itself costs nothing at
  zero replicas.
- Probes no longer notice a broken database connection on one replica. That case is left to the connection pool's
  retries, the error-rate metrics and alerts.
- Rollback means redeploying the previous SHA. Thanks to expand/contract, the older code still works with the newer
  schema. Schema changes are never rolled back automatically.
- Not covered yet: alerts and dashboards in Azure Monitor (telemetry is OpenTelemetry, ready for an OTLP endpoint), a
  staging environment, and blue/green traffic splitting with multiple revisions.
