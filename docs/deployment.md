# Deployment

Liveforge deploys to **Azure Container Apps** with Bicep templates ([`infra/`](../infra)) and a manual GitHub
Actions workflow ([`deploy.yml`](../.github/workflows/deploy.yml)). [ADR-0009](adr/0009-deployment-on-azure-container-apps.md)
explains why it is built this way. For a public demo that sleeps when nobody uses it, see [demo.md](demo.md).

```
                     Internet
                        │ HTTPS
┌───────────────────────┼──────────────── virtual network ───────────────────────────┐
│  Container Apps env   ▼                                                            │
│   ┌──────────────────────────┐         ┌──────────────────────┐                    │
│   │ API (0..3 replicas)      │────────▶│ Postgres Flexible    │  private access    │
│   │ ingress, autoscale       │         │ Server (B1ms)        │                    │
│   └──────────────────────────┘    ┌───▶└──────────────────────┘                    │
│   ┌──────────────────────────┐    │    ┌──────────────────────┐                    │
│   │ Migrations job (manual)  │────┘    │ Azure Managed Redis  │  private endpoint  │
│   └──────────────────────────┘         └──────────────────────┘                    │
└────────────────────────────────────────────────────────────────────────────────────┘
      both read their secrets from Key Vault with a managed identity
```

## What a deploy does

The **Deploy** workflow takes a commit on `main` that CI has already built, tested and pushed to GHCR. CI tags two
images with the commit's SHA: `liveforge-api` and `liveforge-migrator`. The workflow then runs these steps:

1. **Platform** (`infra/platform.bicep`) creates or updates the network, Postgres, Redis, Key Vault, the identity and
   the Container Apps environment. It is idempotent, so a deploy with no infrastructure change leaves them as they
   are.
2. **Signing key**: the first deploy generates the JWT signing key and stores it in Key Vault. Later deploys keep it.
3. **Migrations**: the workflow updates the job to the new `liveforge-migrator` image, runs it and waits for it to
   succeed. If it fails, the deploy stops and the running API is left as it was.
4. **API** (`infra/api.bicep`) creates a new revision. Traffic moves to it once its replicas pass their probes.
5. **Smoke test**: the workflow calls `/alive`, then a leaderboard read that goes through Postgres.

## One-time setup

You need an Azure subscription and the Azure CLI. These steps create a resource group, an identity that GitHub can
sign in as without a stored credential (OIDC), and the GitHub settings the workflow reads.

1. **Resource group and resource providers.**

   ```bash
   az group create --name rg-liveforge --location westeurope
   ```

   ```bash
   for p in Microsoft.App Microsoft.DBforPostgreSQL Microsoft.Cache Microsoft.Network Microsoft.KeyVault Microsoft.OperationalInsights; do az provider register --namespace "$p"; done
   ```

2. **Deployment identity**: an app registration and its service principal.

   ```bash
   app_id=$(az ad app create --display-name liveforge-deploy --query appId -o tsv)
   ```

   ```bash
   sp_id=$(az ad sp create --id "$app_id" --query id -o tsv)
   ```

3. **Federated credential.** Only workflows running in this repository's `production` environment can sign in.

   ```bash
   az ad app federated-credential create --id "$app_id" --parameters '{"name":"github-production","issuer":"https://token.actions.githubusercontent.com","subject":"repo:DonProblema/liveforge:environment:production","audiences":["api://AzureADTokenExchange"]}'
   ```

4. **Roles on the resource group only.** *Contributor* deploys the resources. *Role Based Access Control
   Administrator* lets the template grant the app's identity read access to Key Vault.

   ```bash
   rg_id=$(az group show --name rg-liveforge --query id -o tsv)
   ```

   ```bash
   az role assignment create --assignee-object-id "$sp_id" --assignee-principal-type ServicePrincipal --role Contributor --scope "$rg_id"
   ```

   ```bash
   az role assignment create --assignee-object-id "$sp_id" --assignee-principal-type ServicePrincipal --role "Role Based Access Control Administrator" --scope "$rg_id"
   ```

5. **GitHub environment.** In the repository, go to Settings → Environments, create `production` and add a required
   reviewer if you want approvals.
   - **Variables:**

     | Variable | Value |
     |---|---|
     | `AZURE_CLIENT_ID` | `$app_id` |
     | `AZURE_TENANT_ID` | `az account show --query tenantId -o tsv` |
     | `AZURE_SUBSCRIPTION_ID` | `az account show --query id -o tsv` |
     | `AZURE_RESOURCE_GROUP` | `rg-liveforge` |
     | `AZURE_DEPLOYER_OBJECT_ID` | `$sp_id` |
     | `CORS_ALLOWED_ORIGINS` | Optional. Browser origins of WebGL builds, as a JSON array: `["https://you.itch.io"]` |

   - **Secret:** `POSTGRES_ADMIN_PASSWORD`, a long random password.
6. **Container images.** The workflow pulls from GHCR without credentials, so make the `liveforge-api` and
   `liveforge-migrator` packages public: Package settings → Change visibility.
7. **First deploy:** go to Actions → Deploy → Run workflow. It takes roughly 15–25 minutes, mostly creating Postgres
   and Redis. Later deploys take a few minutes.

## Operating it

- **Roll back:** run Deploy with the previous commit's SHA. Migrations are expand/contract (ADR-0009), so older code
  keeps working on the newer schema.
- **Logs:** they go to the `log-liveforge` Log Analytics workspace (`ContainerAppConsoleLogs_CL`). For the migrations
  job, open Container Apps → `job-liveforge-migrations` → Execution history.
- **Rotate the signing key:** create a new version of the `jwt-signing-key` secret, then restart the API's revision.
  Access tokens signed with the old key are rejected with 401. Clients then use their refresh token, which is opaque,
  stored in Postgres and unaffected (ADR-0004), so players stay signed in. To avoid even that one extra round trip,
  the JWKS would have to publish both keys for one access-token lifetime, which is not built yet.
- **Cost while idle:** Container Apps costs nothing at zero replicas. Postgres B1ms and the smallest Managed Redis
  are billed while they exist, a few tens of dollars a month in total. Check the
  [pricing calculator](https://azure.microsoft.com/pricing/calculator/) for your region.
- **Tear down:** delete the resource group with the command below. Key Vault is then soft-deleted for 7 days, and its
  name stays reserved until it is purged.

  ```bash
  az group delete --name rg-liveforge
  ```

## Validating changes without deploying

CI does not deploy. Check template changes locally:

```bash
az bicep build --file infra/platform.bicep
```

Run the same command for `infra/migrations-job.bicep` and `infra/api.bicep`. A what-if against a real subscription
shows the changes a deploy would make:

```bash
az deployment group what-if --resource-group rg-liveforge --template-file infra/api.bicep --parameters ...
```

The migrations image can be tried against any Postgres:

```bash
docker run --rm -e ConnectionStrings__liveforge="Host=...;Database=liveforge;Username=...;Password=..." ghcr.io/donproblema/liveforge-migrator:latest
```
