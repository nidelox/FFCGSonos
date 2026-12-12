targetScope = 'resourceGroup'

@description('Azure region for persistent resources.')
param location string = resourceGroup().location

@description('Stable environment identifier used to derive globally unique resource names.')
@allowed([
  'dev'
  'test'
  'qa'
  'stage'
  'prod'
])
@minLength(1)
@maxLength(5)
param environmentName string

@description('Three-character lowercase Azure region code used in resource names.')
@minLength(2)
@maxLength(3)
param regionCode string = 'swe'

@description('Storage redundancy for the application data.')
@allowed([
  'Standard_LRS'
  'Standard_ZRS'
  'Standard_GRS'
  'Standard_RAGRS'
  'Standard_GZRS'
  'Standard_RAGZRS'
])
param storageSku string = 'Standard_LRS'

@description('Key Vault service tier.')
@allowed([
  'standard'
  'premium'
])
param keyVaultSku string = 'standard'

var authorizationContainerName = 'sonos-authorization-state'
var connectionContainerName = 'office-sonos-connections'
var keyContainerName = 'office-sonos-keys'
var dataProtectionKeyName = 'office-sonos-data-protection'

resource storage 'Microsoft.Storage/storageAccounts@2026-09-01' = {
  name: 'stsonos${environmentName}${regionCode}'
  location: location
  kind: 'StorageV2'
  sku: {
    name: storageSku
  }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2026-09-01' existing = {
  parent: storage
  name: 'default'
}

resource authorizationContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobs
  name: authorizationContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource connectionContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobs
  name: connectionContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource keyContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2026-09-01' = {
  parent: blobs
  name: keyContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource vault 'Microsoft.KeyVault/vaults@2026-05-15' = {
  name: 'kv-sonos-${environmentName}-${regionCode}'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: keyVaultSku
    }
    accessPolicies: []
    enableRbacAuthorization: true
    enableSoftDelete: true
    enablePurgeProtection: true
    softDeleteRetentionInDays: 90
  }
}

resource dataProtectionKey 'Microsoft.KeyVault/vaults/keys@2026-05-15' = {
  parent: vault
  name: dataProtectionKeyName
  properties: {
    kty: 'RSA'
    keySize: 2048
    keyOps: [
      'wrapKey'
      'unwrapKey'
    ]
    attributes: {
      enabled: true
    }
  }
}

output storageAccountName string = storage.name
output blobServiceUri string = storage.properties.primaryEndpoints.blob
output keyBlobUri string = '${storage.properties.primaryEndpoints.blob}${keyContainerName}/dataprotection.xml'
output keyVaultName string = vault.name
output keyVaultUri string = vault.properties.vaultUri
output dataProtectionKeyUri string = '${vault.properties.vaultUri}keys/${dataProtectionKeyName}'
