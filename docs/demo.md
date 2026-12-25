# Public demo

A copy of the API that strangers can use, built to cost nothing while nobody does.
[ADR-0016](adr/0016-a-demo-that-sleeps.md) explains the design; for the real thing, see [deployment.md](deployment.md).

```
Browser ──HTTPS / WebSocket──▶ Container app, 0 or 1 replica
                               ┌────────────────────────────┐
                               │ API ──localhost──▶ Redis   │ ──TLS──▶ serverless Postgres
                               └────────────────────────────┘
```

Deploying is manual: merging to `main` publishes images, never the demo.

## One-time setup

1. **Database.** Create a Postgres 17 database with a provider that suspends it when idle, such as Neon, in a region
   close to the Azure one. Use the direct connection, not the pooled one, and write it in Npgsql's format:

   ```
   Host=<host>;Database=<db>;Username=<user>;Password=<password>;SSL Mode=Require;Maximum Pool Size=5;Connection Idle Lifetime=60
   ```

   The last setting closes idle connections, so that the database can suspend.

2. **Signing key.** Keep it: with a new one, everybody has to sign in again.

   ```bash
   openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out demo-key.pem
   ```

3. **Azure.** Create a resource group for the demo only, and an identity for GitHub to sign in as: steps 1 to 4 of
   [deployment.md](deployment.md#one-time-setup), with two differences. The subject of the federated credential ends in
   `environment:demo`, and the identity needs only the *Contributor* role.

4. **Budget.** Before the first deploy, add a budget with an email alert to that resource group (Cost Management →
   Budgets). It warns; it does not stop anything.

5. **GitHub environment.** Settings → Environments → `demo`:

   | Kind | Name | Value |
   |---|---|---|
   | Secret | `DEMO_POSTGRES_CONNECTION` | The connection string from step 1 |
   | Secret | `DEMO_JWT_SIGNING_KEY_PEM` | The contents of `demo-key.pem` |
   | Variable | `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | As in deployment.md |
   | Variable | `AZURE_RESOURCE_GROUP` | The demo's resource group |
   | Variable | `CORS_ALLOWED_ORIGINS` | Pages that may call it, as a JSON array: `["https://demo.example.com"]` |

6. **Images.** Make the `liveforge-api` and `liveforge-migrator` packages public, as in deployment.md.

Then run **Actions → Deploy demo**.

## Operating it

- **Sleeping and waking.** About five minutes after the last request the replica stops, and the next request starts it.
  To spare visitors the wait for a while, deploy with *keepAwake*; deploy again without it to go back.
- **Cost.** One replica uses 0.5 vCPU and 1 GiB. The monthly free grant of Container Apps (180,000 vCPU-seconds and
  360,000 GiB-seconds per subscription, as of December 2026) covers 100 hours of it. Past that, or with *keepAwake*, it
  is billed per second.
- **Limits.** One replica at most. Sign-ins are limited per IP and writes per player, as everywhere else.
- **Take it down:** `az group delete --name <resource group>`, and delete the database at its provider.
