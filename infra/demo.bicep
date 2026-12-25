// A public demo of the API that costs nothing while nobody is looking (ADR-0016): one container app, scaled to zero,
// with Redis next to the API in the same replica, and a serverless Postgres outside Azure.
// Not for production: see platform.bicep, migrations-job.bicep and api.bicep. Deployed by deploy-demo.yml.
targetScope = 'resourceGroup'

param location string = resourceGroup().location
param prefix string = 'liveforge-demo'

@description('API image, e.g. ghcr.io/<owner>/liveforge-api:<git sha>.')
param image string

@description('Redis image: the official one, from a mirror that does not throttle anonymous pulls. Every cold start pulls it.')
param redisImage string = 'public.ecr.aws/docker/library/redis:7-alpine'

@secure()
@description('Npgsql connection string of the demo database.')
param postgresConnectionString string

@secure()
@description('EC P-256 private key (PEM) that signs access tokens. Keep it across deploys, or every player is signed out.')
param jwtSigningKeyPem string

@description('Browser origins allowed to call the API, e.g. ["https://demo.example.com"].')
param corsAllowedOrigins array = []

@description('True keeps the replica running, so the first visitor does not wait. It is then billed around the clock.')
param keepAwake bool = false

var corsSettings = [for (origin, i) in corsAllowedOrigins: { name: 'Cors__AllowedOrigins__${i}', value: origin }]

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${prefix}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    // A stranger hammering the API must not turn into a logging bill.
    workspaceCapping: { dailyQuotaGb: json('0.1') }
  }
}

resource environment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: 'cae-${prefix}'
  location: location
  properties: {
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

resource api 'Microsoft.App/containerApps@2025-01-01' = {
  name: 'ca-${prefix}'
  location: location
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      secrets: [
        { name: 'postgres-connection', value: postgresConnectionString }
        { name: 'jwt-signing-key', value: jwtSigningKeyPem }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          // Together, the two containers must add up to one of the sizes Container Apps offers: 0.5 vCPU and 1 GiB.
          resources: { cpu: json('0.4'), memory: '0.8Gi' }
          env: concat([
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'ConnectionStrings__liveforge', secretRef: 'postgres-connection' }
            // Containers of a replica share the network. Redis may start a moment later than the API: keep trying.
            { name: 'ConnectionStrings__redis', value: 'localhost:6379,abortConnect=false' }
            { name: 'Auth__Jwt__SigningKeyPem', secretRef: 'jwt-signing-key' }
            { name: 'ForwardedHeaders__Enabled', value: 'true' }
            // Strangers write here: no emails, no names of their own.
            { name: 'Accounts__GuestsOnly', value: 'true' }
            // Leave Postgres alone when nothing happens, so that it can go to sleep.
            { name: 'Matchmaking__IdleTickInterval', value: '00:30:00' }
            { name: 'Leaderboards__Rollover__Interval', value: '00:30:00' }
          ], corsSettings)
          probes: [
            {
              type: 'Startup'
              httpGet: { path: '/alive', port: 8080 }
              periodSeconds: 1
              failureThreshold: 60
            }
            {
              type: 'Liveness'
              httpGet: { path: '/alive', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
          ]
        }
        {
          name: 'redis'
          image: redisImage
          // Reachable only from inside the replica. Never evicts, never writes to disk.
          command: ['sh', '-c']
          args: ['exec redis-server --bind 127.0.0.1 --save "" --appendonly no --maxmemory 100mb --maxmemory-policy noeviction']
          resources: { cpu: json('0.1'), memory: '0.2Gi' }
        }
      ]
      scale: {
        minReplicas: keepAwake ? 1 : 0
        // Never more: each replica has its own Redis, so two of them would be two different games.
        maxReplicas: 1
      }
    }
  }
}

output fqdn string = api.properties.configuration.ingress.fqdn
