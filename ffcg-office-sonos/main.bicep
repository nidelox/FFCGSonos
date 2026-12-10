targetScope = 'resourceGroup'

@description('Stable environment identifier; use the same value for every deployment.')
@minLength(1)
param environmentName string

@description('Azure region for the application resources.')
param location string = resourceGroup().location

@description('Provision a temporary public bootstrap image to establish the system-assigned identity.')
param bootstrap bool = false

@description('Private GHCR image reference, preferably an immutable digest.')
@minLength(1)
param image string

@description('GitHub account with read access to the private package.')
@minLength(1)
param registryUsername string

@secure()
@description('GitHub token with read access to the private package.')
param registryPassword string

@description('Tenant ID for the existing API and SPA registrations.')
@minLength(1)
param tenantId string

@description('Client ID of the existing API registration.')
@minLength(1)
param apiClientId string

@description('Audience of the existing API registration.')
@minLength(1)
param apiAudience string

@description('Sonos integration client ID.')
@minLength(1)
param sonosClientId string

@description('Name of the separately provisioned Key Vault secret containing the Sonos client secret.')
param sonosClientSecretName string = 'sonos-client-secret'

@description('Storage redundancy for persistent application data.')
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

var suffix = uniqueString(resourceGroup().id, environmentName)
var appName = 'office-sonos-${suffix}'

module persistence './persistence.bicep' = {
  name: 'office-sonos-persistence'
  params: {
    environmentName: environmentName
    location: location
    storageSku: storageSku
    keyVaultSku: keyVaultSku
  }
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2026-03-01' = {
  name: 'office-sonos-logs-${suffix}'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource environment 'Microsoft.App/managedEnvironments@2026-07-01' = {
  name: 'office-sonos-env-${suffix}'
  location: location
  properties: {
    environmentMode: 'ConsumptionOnly'
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: workspace.properties.customerId
        sharedKey: workspace.listKeys().primarySharedKey
      }
    }
  }
}

var origin = 'https://${appName}.${environment.properties.defaultDomain}'

resource app 'Microsoft.App/containerApps@2026-07-01' = {
  name: appName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    environmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        allowInsecure: false
        targetPort: bootstrap ? 80 : 8080
        transport: 'auto'
      }
      secrets: bootstrap ? [] : [
        {
          name: 'ghcr-pull-token'
          value: registryPassword
        }
      ]
      registries: bootstrap ? [] : [
        {
          server: 'ghcr.io'
          username: registryUsername
          passwordSecretRef: 'ghcr-pull-token'
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'office-sonos'
          image: bootstrap ? 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest' : image
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: bootstrap ? [] : [
            {
              name: 'AzureAd__TenantId'
              value: tenantId
            }
            {
              name: 'AzureAd__ClientId'
              value: apiClientId
            }
            {
              name: 'AzureAd__Audience'
              value: apiAudience
            }
            {
              name: 'Sonos__ClientId'
              value: sonosClientId
            }
            {
              name: 'Sonos__RedirectUri'
              value: '${origin}/api/sonos/callback'
            }
            {
              name: 'Sonos__AuthorizationState__BlobServiceUri'
              value: persistence.outputs.blobServiceUri
            }
            {
              name: 'Sonos__Connection__BlobServiceUri'
              value: persistence.outputs.blobServiceUri
            }
            {
              name: 'DataProtection__KeyBlobUri'
              value: persistence.outputs.keyBlobUri
            }
            {
              name: 'DataProtection__KeyVaultKeyUri'
              value: persistence.outputs.dataProtectionKeyUri
            }
            {
              name: 'KeyVault__VaultUri'
              value: persistence.outputs.keyVaultUri
            }
            {
              name: 'KeyVault__SonosClientSecretName'
              value: sonosClientSecretName
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
      }
    }
  }
}

module access './access.bicep' = {
  name: 'office-sonos-access'
  params: {
    principalId: app.identity.principalId
    storageAccountName: persistence.outputs.storageAccountName
    keyVaultName: persistence.outputs.keyVaultName
  }
}

output appName string = app.name
output appOrigin string = 'https://${app.properties.configuration.ingress.fqdn}'
output appPrincipalId string = app.identity.principalId
output keyVaultName string = persistence.outputs.keyVaultName
