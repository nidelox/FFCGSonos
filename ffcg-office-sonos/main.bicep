targetScope = 'resourceGroup'

@description('Stable environment identifier; use the same value for every deployment.')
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

@description('Three-character lowercase Azure region code used in resource names, for example swe for Sweden Central.')
@minLength(2)
@maxLength(3)
param regionCode string = 'swe'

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
@minLength(1)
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

var resourceNameSuffix = 'sonos-${environmentName}-${regionCode}'
var appName = 'ca-${resourceNameSuffix}'

module persistence './persistence.bicep' = {
  name: 'office-sonos-persistence'
  params: {
    environmentName: environmentName
    regionCode: regionCode
    location: location
    storageSku: storageSku
    keyVaultSku: keyVaultSku
  }
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2026-03-01' = {
  name: 'log-${resourceNameSuffix}'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource environment 'Microsoft.App/managedEnvironments@2026-07-01' = {
  name: 'cae-${resourceNameSuffix}'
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
          name: appName
          image: bootstrap ? 'mcr.microsoft.com/k8se/quickstart:latest' : image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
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
        rules: [
          {
            name: 'http'
            http: {
              metadata: {
                concurrentRequests: '10'
              }
            }
          }
          {
            name: 'weekday-office-hours'
            custom: {
              type: 'cron'
              metadata: {
                timezone: 'Europe/Stockholm'
                start: '0 8 * * 1-5'
                end: '0 18 * * 1-5'
                desiredReplicas: '1'
              }
            }
          }
        ]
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
