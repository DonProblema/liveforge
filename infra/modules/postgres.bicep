// Postgres Flexible Server with private access only. Writes the API's connection string to Key Vault.
param location string
param name string
param subnetId string
param privateDnsZoneId string
param keyVaultName string

@description('Administrator login. The API uses it too for now; see ADR-0009 for the planned least-privilege role.')
param administratorLogin string = 'liveforge_admin'

@secure()
param administratorPassword string

@description('Burstable B1ms is enough for a demo. Its max_connections is 50: keep pool size x max replicas below it.')
param skuName string = 'Standard_B1ms'
param skuTier string = 'Burstable'

@description('Npgsql pool size per API replica.')
param maxPoolSize int

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: name
  location: location
  sku: { name: skuName, tier: skuTier }
  properties: {
    version: '17'
    administratorLogin: administratorLogin
    administratorLoginPassword: administratorPassword
    storage: { storageSizeGB: 32, autoGrow: 'Enabled' }
    backup: { backupRetentionDays: 7, geoRedundantBackup: 'Disabled' }
    highAvailability: { mode: 'Disabled' }
    network: {
      delegatedSubnetResourceId: subnetId
      privateDnsZoneArmResourceId: privateDnsZoneId
      publicNetworkAccess: 'Disabled'
    }
  }
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: server
  name: 'liveforge'
  properties: { charset: 'UTF8', collation: 'en_US.utf8' }
}

resource keyVault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: keyVaultName
}

resource connectionSecret 'Microsoft.KeyVault/vaults/secrets@2024-11-01' = {
  parent: keyVault
  name: 'postgres-connection'
  properties: {
    value: 'Host=${server.properties.fullyQualifiedDomainName};Database=${database.name};Username=${administratorLogin};Password=${administratorPassword};SSL Mode=Require;Maximum Pool Size=${maxPoolSize}'
  }
}

output name string = server.name
