# Azure infrastructure

`persistence.bicep` provisions the persistent resources for the Office Sonos
application: a storage account with private authorization-state, connection,
and Data Protection containers, and an RBAC-enabled Key Vault containing an
RSA Data Protection key. It does not create the Container App or put the Sonos
client secret in the vault.

## Provisioning and retention

Deploy to an existing resource group in incremental mode using Azure CLI and
Bicep. Choose an `environmentName` once and keep it and the resource group
unchanged: together they determine the storage and vault names. The deploying
identity needs permission to create storage accounts, blob containers, vaults,
and keys. Register the `Microsoft.Storage` and `Microsoft.KeyVault` resource
providers first if necessary.

```powershell
az bicep build --file .\persistence.bicep
az deployment group what-if `
  --resource-group <resource-group> `
  --template-file .\persistence.bicep `
  --parameters environmentName=<stable-environment-name>
```

Review the what-if result before deploying. The default storage SKU is
`Standard_LRS` and the default vault SKU is `standard`; `location` defaults to
the resource group's location. For initial creation, use `az deployment group
create` with the same template and parameters after review.

`main.bicep` adds a Container Apps environment, Log Analytics workspace, app,
and system-identity role assignments. Its `bootstrap` parameter temporarily
deploys a public Microsoft sample image so the identity can be created before
the app starts; the sample is not the Office Sonos application. The operator
must then configure the Sonos secret and external redirect URIs and deploy the
real private GHCR image with `bootstrap=false`. Do not run bootstrap again
against a live application: it would replace the current revision.

The app's identity receives Storage Blob Data Contributor at storage-account
scope because the application calls `CreateIfNotExists` for its state and
connection containers. It also receives Key Vault Secrets User and Key Vault
Crypto User. Supply the GHCR pull token through the secure `registryPassword`
parameter, not a checked-in parameter file.

Do not delete or replace the storage account, its connection or key containers,
or the Key Vault when releasing or rolling back the application. Retain the
Data Protection key blob and keep previous Key Vault key versions enabled so
existing connection data remains decryptable. The vault has soft delete and
purge protection enabled; purge protection cannot be disabled after creation.
The deployment outputs only resource identifiers and URIs, not credentials.
