// Everything the API needs that outlives a release: network, Postgres, Redis, Key Vault, identity and the
// Container Apps environment. Deployed first by .github/workflows/deploy.yml; see docs/deployment.md.
targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Prefix of every resource name.')
param prefix string = 'liveforge'

@secure()
@description('Postgres administrator password. Kept in a GitHub secret and copied into Key Vault on each deploy.')
param postgresAdministratorPassword string

@description('Object id of the principal that deploys (the GitHub Actions identity): it writes the JWT signing key.')
param deployerPrincipalId string

@description('Npgsql pool size per API replica. Pool size x API max replicas must stay below Postgres max_connections.')
param postgresMaxPoolSize int = 12

// Globally unique names (Key Vault, Postgres, Redis) get a stable suffix derived from the resource group.
var suffix = take(uniqueString(resourceGroup().id), 8)

// Built-in roles.
var keyVaultSecretsUser = '4633458b-17de-408a-b874-0445c86b69e6'
var keyVaultSecretsOfficer = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${prefix}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

// The identity the API and the migrations job run as: reads their secrets from Key Vault, nothing else.
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${prefix}-api'
  location: location
}

resource keyVault 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: 'kv-${prefix}-${suffix}'
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
  }
}

resource appReadsSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, identity.id, keyVaultSecretsUser)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsUser)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource deployerWritesSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, deployerPrincipalId, keyVaultSecretsOfficer)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsOfficer)
    principalId: deployerPrincipalId
    principalType: 'ServicePrincipal'
  }
}

module network 'modules/network.bicep' = {
  name: 'network'
  params: { location: location, name: 'vnet-${prefix}' }
}

// A Postgres server with private access needs a zone whose name ends in .postgres.database.azure.com.
module postgresDns 'modules/private-dns-zone.bicep' = {
  name: 'postgres-dns'
  params: { name: '${prefix}.private.postgres.database.azure.com', vnetId: network.outputs.id }
}

module redisDns 'modules/private-dns-zone.bicep' = {
  name: 'redis-dns'
  params: { name: 'privatelink.redis.azure.net', vnetId: network.outputs.id }
}

module postgres 'modules/postgres.bicep' = {
  name: 'postgres'
  params: {
    location: location
    name: 'psql-${prefix}-${suffix}'
    subnetId: network.outputs.postgresSubnetId
    // A module output: the server waits for the whole zone module, network link included.
    privateDnsZoneId: postgresDns.outputs.id
    keyVaultName: keyVault.name
    administratorPassword: postgresAdministratorPassword
    maxPoolSize: postgresMaxPoolSize
  }
}

module redis 'modules/redis.bicep' = {
  name: 'redis'
  params: {
    location: location
    name: 'redis-${prefix}-${suffix}'
    privateEndpointsSubnetId: network.outputs.privateEndpointsSubnetId
    privateDnsZoneId: redisDns.outputs.id
    keyVaultName: keyVault.name
  }
}

resource environment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: 'cae-${prefix}'
  location: location
  properties: {
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
    vnetConfiguration: {
      infrastructureSubnetId: network.outputs.containerAppsSubnetId
      internal: false
    }
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

output environmentId string = environment.id
output identityId string = identity.id
output keyVaultName string = keyVault.name
output keyVaultUri string = keyVault.properties.vaultUri
