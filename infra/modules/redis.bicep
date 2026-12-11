// Azure Managed Redis behind a private endpoint. Writes the API's connection string to Key Vault.
// (Azure Cache for Redis, the older service, is being retired; Managed Redis is its replacement.)
param location string
param name string
param privateEndpointsSubnetId string
param privateDnsZoneId string
param keyVaultName string

@description('Smallest Balanced size: enough for a demo, and the rankings are rebuildable from Postgres (ADR-0006).')
param skuName string = 'Balanced_B0'

resource redis 'Microsoft.Cache/redisEnterprise@2025-07-01' = {
  name: name
  location: location
  sku: { name: skuName }
  properties: {
    minimumTlsVersion: '1.2'
    publicNetworkAccess: 'Disabled'
  }
}

resource database 'Microsoft.Cache/redisEnterprise/databases@2025-07-01' = {
  parent: redis
  name: 'default'
  properties: {
    clientProtocol: 'Encrypted'
    port: 10000
    // One endpoint that behaves like a single Redis: no cluster-aware client needed.
    clusteringPolicy: 'EnterpriseCluster'
    // Rankings and rate-limit state must never be evicted silently (ADR-0006).
    evictionPolicy: 'NoEviction'
    // Key-based auth for now; Entra ID auth is a follow-up (ADR-0009).
    accessKeysAuthentication: 'Enabled'
  }
}

resource privateEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = {
  name: 'pe-${name}'
  location: location
  properties: {
    subnet: { id: privateEndpointsSubnetId }
    privateLinkServiceConnections: [
      {
        name: 'redis'
        properties: { privateLinkServiceId: redis.id, groupIds: ['redisEnterprise'] }
      }
    ]
  }
}

resource dnsGroup 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = {
  parent: privateEndpoint
  name: 'default'
  properties: {
    privateDnsZoneConfigs: [{ name: 'redis', properties: { privateDnsZoneId: privateDnsZoneId } }]
  }
}

resource keyVault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: keyVaultName
}

resource connectionSecret 'Microsoft.KeyVault/vaults/secrets@2024-11-01' = {
  parent: keyVault
  name: 'redis-connection'
  properties: {
    value: '${redis.properties.hostName}:${database.properties.port},password=${database.listKeys().primaryKey},ssl=True,abortConnect=False'
  }
}

output name string = redis.name
