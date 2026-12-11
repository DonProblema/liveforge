// A private DNS zone linked to the platform's virtual network, so private hosts resolve from inside it.
param name string
param vnetId string

resource zone 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: name
  location: 'global'
}

resource link 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {
  parent: zone
  name: 'platform-vnet'
  location: 'global'
  properties: {
    registrationEnabled: false
    virtualNetwork: { id: vnetId }
  }
}

// Anything using this output waits for the whole module, so the zone is already linked to the network.
output id string = zone.id
