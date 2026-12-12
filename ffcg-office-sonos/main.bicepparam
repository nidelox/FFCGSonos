using './main.bicep'

param environmentName = readEnvironmentVariable('OFFICE_SONOS_ENVIRONMENT')
param regionCode = readEnvironmentVariable('OFFICE_SONOS_REGION_CODE', 'swe')
param bootstrap = bool(readEnvironmentVariable('OFFICE_SONOS_BOOTSTRAP', 'false'))
param image = readEnvironmentVariable('OFFICE_SONOS_IMAGE')
param registryUsername = readEnvironmentVariable('GHCR_USERNAME')
param registryPassword = readEnvironmentVariable('GHCR_PULL_TOKEN')
param tenantId = readEnvironmentVariable('ENTRA_TENANT_ID')
param apiClientId = readEnvironmentVariable('ENTRA_API_CLIENT_ID')
param apiAudience = readEnvironmentVariable('ENTRA_API_AUDIENCE')
param sonosClientId = readEnvironmentVariable('SONOS_CLIENT_ID')
param storageSku = readEnvironmentVariable('OFFICE_SONOS_STORAGE_SKU', 'Standard_LRS')
param keyVaultSku = readEnvironmentVariable('OFFICE_SONOS_KEY_VAULT_SKU', 'standard')
