// Private network for the platform: Container Apps, Postgres and Redis talk over private addresses only.
param location string
param name string

@description('Address space of the virtual network. Three small subnets are carved out of it.')
param addressPrefix string = '10.40.0.0/24'

resource vnet 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: name
  location: location
  properties: {
    addressSpace: { addressPrefixes: [addressPrefix] }
    subnets: [
      {
        // A workload-profiles environment needs at least a /27, delegated to Container Apps.
        name: 'snet-container-apps'
        properties: {
          addressPrefix: cidrSubnet(addressPrefix, 27, 0)
          delegations: [{ name: 'container-apps', properties: { serviceName: 'Microsoft.App/environments' } }]
        }
      }
      {
        // Postgres Flexible Server with private access is injected into its own delegated subnet.
        name: 'snet-postgres'
        properties: {
          addressPrefix: cidrSubnet(addressPrefix, 28, 2)
          delegations: [{ name: 'postgres', properties: { serviceName: 'Microsoft.DBforPostgreSQL/flexibleServers' } }]
        }
      }
      {
        // Private endpoints (Redis).
        name: 'snet-private-endpoints'
        properties: {
          addressPrefix: cidrSubnet(addressPrefix, 28, 3)
        }
      }
    ]
  }
}

output id string = vnet.id
output containerAppsSubnetId string = vnet.properties.subnets[0].id
output postgresSubnetId string = vnet.properties.subnets[1].id
output privateEndpointsSubnetId string = vnet.properties.subnets[2].id
