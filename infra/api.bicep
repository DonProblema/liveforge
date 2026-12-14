// The API's Container App. Deployed last by the deploy workflow, once migrations have succeeded. See ADR-0009.
targetScope = 'resourceGroup'

param location string = resourceGroup().location
param prefix string = 'liveforge'

@description('API image, e.g. ghcr.io/<owner>/liveforge-api:<git sha>.')
param image string

param environmentId string
param identityId string
param keyVaultUri string

@description('0 scales to zero when idle (cheap, with a cold start on the first request); 1 keeps one replica warm.')
@minValue(0)
param minReplicas int = 0

@description('Pool size per replica x this must stay below Postgres max_connections (see platform.bicep).')
@minValue(1)
param maxReplicas int = 3

@description('In-flight requests per replica before another one is added.')
param concurrentRequestsPerReplica int = 100

@description('Browser origins allowed to call the API (CORS), e.g. a WebGL build on https://<user>.itch.io. Empty: none.')
param corsAllowedOrigins array = []

// Key Vault references, resolved by the app's identity. jwt-signing-key is shared by every replica, so a token
// signed by one is valid on all of them (ADR-0004).
var secretNames = ['postgres-connection', 'redis-connection', 'jwt-signing-key']

// Browser origins become Cors__AllowedOrigins__<n>: how .NET configuration binds an array.
var corsSettings = [for (origin, i) in corsAllowedOrigins: { name: 'Cors__AllowedOrigins__${i}', value: origin }]

resource api 'Microsoft.App/containerApps@2025-01-01' = {
  name: 'ca-${prefix}-api'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identityId}': {} }
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
        // SignalR clients negotiate in one request and connect in the next; both must reach the same replica
        // (ADR-0010). Single-revision mode, as here, is required for this.
        stickySessions: { affinity: 'sticky' }
      }
      secrets: [for name in secretNames: { name: name, keyVaultUrl: '${keyVaultUri}secrets/${name}', identity: identityId }]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: concat([
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'ConnectionStrings__liveforge', secretRef: 'postgres-connection' }
            { name: 'ConnectionStrings__redis', secretRef: 'redis-connection' }
            { name: 'Auth__Jwt__SigningKeyPem', secretRef: 'jwt-signing-key' }
            // The ingress always sits in front: trust the client IP it reports (per-IP auth rate limit).
            { name: 'ForwardedHeaders__Enabled', value: 'true' }
          ], corsSettings)
          // Probes check the process only. /health also checks Postgres and Redis: as a readiness probe, an outage
          // of a shared dependency would take every replica out of rotation at once, turning degraded into down.
          probes: [
            {
              type: 'Startup'
              httpGet: { path: '/alive', port: 8080 }
              periodSeconds: 2
              failureThreshold: 30
            }
            {
              type: 'Liveness'
              httpGet: { path: '/alive', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: { path: '/alive', port: 8080 }
              periodSeconds: 5
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: [
          {
            name: 'http'
            http: { metadata: { concurrentRequests: string(concurrentRequestsPerReplica) } }
          }
        ]
      }
    }
  }
}

output fqdn string = api.properties.configuration.ingress.fqdn
output latestRevision string = api.properties.latestRevisionName
