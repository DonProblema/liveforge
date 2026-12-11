// The job that applies database migrations: started by the deploy workflow, which waits for it to succeed
// before it rolls out a new API revision. See ADR-0009.
targetScope = 'resourceGroup'

param location string = resourceGroup().location
param prefix string = 'liveforge'

@description('Migrations image (deploy/migrator), e.g. ghcr.io/<owner>/liveforge-migrator:<git sha>.')
param image string

param environmentId string
param identityId string
param keyVaultUri string

resource job 'Microsoft.App/jobs@2025-01-01' = {
  name: 'job-${prefix}-migrations'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identityId}': {} }
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Manual'
      manualTriggerConfig: { parallelism: 1, replicaCompletionCount: 1 }
      replicaTimeout: 600
      // A failed migration is not retried blindly: the deploy stops and a human looks at it.
      replicaRetryLimit: 0
      secrets: [
        { name: 'postgres-connection', keyVaultUrl: '${keyVaultUri}secrets/postgres-connection', identity: identityId }
      ]
    }
    template: {
      containers: [
        {
          name: 'migrations'
          image: image
          resources: { cpu: json('0.5'), memory: '1Gi' }
          // Read by the bundle like the API reads it; never a command-line argument (visible in the job definition).
          env: [{ name: 'ConnectionStrings__liveforge', secretRef: 'postgres-connection' }]
        }
      ]
    }
  }
}

output name string = job.name
