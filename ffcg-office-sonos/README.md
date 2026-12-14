# Azure infrastructure

`persistence.bicep` provisions the persistent resources for the Office Sonos
application: a storage account with private authorization-state, connection,
and Data Protection containers, and an RBAC-enabled Key Vault containing an
RSA Data Protection key. It does not create the Container App or put the Sonos
client secret in the vault.

## Provisioning and retention

Deploy to an existing resource group in incremental mode using Azure CLI and
Bicep. Names follow the [Cloud Adoption Framework naming guidance](https://learn.microsoft.com/en-us/azure/cloud-adoption-framework/ready/azure-best-practices/resource-naming)
using the resource-type abbreviation, workload, environment, and region code.
For example, `ca-sonos-prod-swe` is the app,
`cae-sonos-prod-swe` is its environment, `log-sonos-prod-swe` is the Log
Analytics workspace, and `kv-sonos-prod-swe` is the Key Vault. The storage
account uses the CAF `st` abbreviation and omits separators as required by
Azure. Choose `environmentName` and `regionCode` once and keep them and the
resource group unchanged: they determine the persistent resource names.
`regionCode` is a short lowercase code for the Azure location (default `swe`
for Sweden Central). Names are deterministic and have no instance or unique
suffix; storage account and Key Vault names must be globally available, or
Azure will reject the deployment. The deploying
identity needs permission to create storage accounts, blob containers, vaults,
and keys. Register the `Microsoft.Storage` and `Microsoft.KeyVault` resource
providers first if necessary.

```powershell
az bicep build --file .\persistence.bicep
az deployment group what-if `
  --resource-group <resource-group> `
  --template-file .\persistence.bicep `
  --parameters environmentName=prod regionCode=swe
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

Each app replica has 0.25 vCPU and 0.5 GiB of memory. A cron scaling rule
targets one replica on weekdays from 08:00 to 18:00 in the `Europe/Stockholm`
time zone, including daylight-saving changes. Outside those hours, the app can
scale to zero and HTTP requests can start it again. Scaling is not instantaneous;
the default cooldown after activity is five minutes.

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

## Staged bootstrap

These commands are run from this directory. They create billable Azure
resources only when the operator explicitly runs the `create` command.

1. Select the intended subscription and an existing resource group. The
   deployment identity needs resource write permissions, deployment permissions,
   workspace shared-key access, and `Microsoft.Authorization/roleAssignments/write`
   at the storage account and vault. Register `Microsoft.App`,
   `Microsoft.OperationalInsights`, `Microsoft.Storage`, and
   `Microsoft.KeyVault` as needed.
2. Obtain `tenantId`, `apiClientId`, `apiAudience`, `spaClientId`, and
   `apiScope` from the existing Entra deployment outputs. Keep the existing API
   and SPA registrations and role assignments. Obtain the Sonos integration
   client ID and a GHCR account and token with permission to read the existing
   private package.
3. Set the following environment variables in the current PowerShell session.
   The image can be a placeholder reference for bootstrap; before deploying
   the real app it must identify the published private GHCR image.

   ```powershell
   $env:OFFICE_SONOS_ENVIRONMENT = '<stable-environment-name>'
   $env:OFFICE_SONOS_REGION_CODE = 'swe'
   $env:OFFICE_SONOS_IMAGE = 'ghcr.io/<owner>/<image>:<tag>'
   $env:OFFICE_SONOS_BOOTSTRAP = 'true'
   $env:GHCR_USERNAME = '<github-username>'
   $env:ENTRA_TENANT_ID = '<tenant-id>'
   $env:ENTRA_API_CLIENT_ID = '<api-client-id>'
   $env:ENTRA_API_AUDIENCE = '<api-audience>'
   $env:SONOS_CLIENT_ID = '<sonos-client-id>'
   $token = Read-Host 'GHCR pull token' -AsSecureString
   $env:GHCR_PULL_TOKEN = [System.Net.NetworkCredential]::new('', $token).Password
   Remove-Variable token
   ```

   Do not paste credentials into source files, command history, build
   arguments, or logs. `main.bicepparam` reads the token from the process
   environment. Never write the compiled parameter JSON to disk or print it:
   it contains the token. Use a private terminal and remove the variable after
   deployment with `Remove-Item Env:\GHCR_PULL_TOKEN`.
4. Compile and preview the bootstrap deployment. Review every proposed change,
   especially changes to existing vaults, keys, or storage. The placeholder is
   externally reachable and is not an authenticated app.

   ```powershell
   az bicep build --file .\main.bicep --stdout | Out-Null
   az deployment group what-if `
     --resource-group <resource-group> `
     --parameters .\main.bicepparam
   ```

   Once approved, deploy incrementally:

   ```powershell
   az deployment group create `
     --name office-sonos-bootstrap `
     --resource-group <resource-group> `
     --parameters .\main.bicepparam
   az deployment group show `
     --name office-sonos-bootstrap `
     --resource-group <resource-group> `
     --query properties.outputs --output json
   ```

5. In the new vault, add the Sonos client secret as `sonos-client-secret`
   through the Azure portal. The operator needs appropriate Key Vault secret
   data-plane permissions. Register the returned `appOrigin` as a SPA redirect
   URI on the existing Entra SPA registration, and register exactly
   `<appOrigin>/api/sonos/callback` with the Sonos integration.
6. Publish the real image with the existing Dockerfile, passing the non-secret
   `tenantId`, `spaClientId`, and `apiScope` as its three Vite build arguments.
   Set `OFFICE_SONOS_IMAGE` to its GHCR digest and `OFFICE_SONOS_BOOTSTRAP` to
   `false`. Review what-if again, then deploy using the same parameters and
   resource group. Allow time for role assignments to propagate; if startup
   fails, check identity roles, the vault secret, image pull permissions, and
   logs, then retry the real app deployment.
7. Check `https://<app-host>/health`, then follow the live office smoke test in
   the repository README. A healthy response alone does not verify Entra,
   Sonos, or persistent state.

Use the same environment name, resource group, and SKUs on subsequent
incremental deployments. Never use `bootstrap=true` to retry a real release.
For rollback, redeploy a previously published digest with `bootstrap=false`
and the same configuration; do not delete the vault or storage. Keep old key
versions enabled.

## Automated releases

After bootstrap, the GitHub Actions workflow builds and publishes the image
for each push to `master`, then deploys its immutable digest. It requires the
repository variables and federated Azure identity described by the deployment
configuration; releases fail until those prerequisites are configured.
Superseded commits are skipped before deployment, and deployment jobs are
serialized.

Configure these GitHub Actions repository variables:

| Variable | Value |
| --- | --- |
| `AZURE_CLIENT_ID` | Client ID of the Azure deployment identity |
| `AZURE_TENANT_ID` | Tenant ID of that identity |
| `AZURE_SUBSCRIPTION_ID` | Subscription containing the target resource group |
| `AZURE_RESOURCE_GROUP` | Target resource group |
| `OFFICE_SONOS_ENVIRONMENT` | Same stable environment name used for bootstrap |
| `OFFICE_SONOS_REGION_CODE` | Short lowercase region code used in resource names; defaults to `swe` |
| `OFFICE_SONOS_STORAGE_SKU` | Bootstrap storage SKU; defaults to `Standard_LRS` |
| `OFFICE_SONOS_KEY_VAULT_SKU` | Bootstrap vault SKU; defaults to `standard` |
| `GHCR_IMAGE` | Lowercase package path, `ghcr.io/<owner>/<image>`, without tag or digest |
| `GHCR_USERNAME` | Account with read access to that private package |
| `ENTRA_TENANT_ID` | Existing application tenant ID |
| `ENTRA_API_CLIENT_ID` | Existing API registration client ID |
| `ENTRA_API_AUDIENCE` | Existing API audience output |
| `ENTRA_SPA_CLIENT_ID` | Existing SPA registration client ID |
| `ENTRA_API_SCOPE` | Existing delegated API scope output |
| `SONOS_CLIENT_ID` | Sonos integration client ID |

Store the runtime pull token as the GitHub Actions secret `GHCR_PULL_TOKEN`.
Use a GitHub credential authorized for the private package with only the
necessary package read permissions; if required, authorize it for the
organization's SSO. The workflow's separate `GITHUB_TOKEN` needs package
write access to the existing package and is used only for publishing.

Create a separate Entra deployment identity with a GitHub OIDC federated
credential restricted to this repository's `master` branch and audience
`api://AzureADTokenExchange`. Use the exact subject claim GitHub supplies for
the repository; its format depends on repository settings. Grant the identity
only the resource deployment and role-assignment permissions needed at the
target scope. Azure login uses federation, not an Azure client secret.

The workflow fails if required deployment inputs are absent, or if the latest
revision is not ready with the expected digest and an HTTP 200 health response
within the retry window. Health does not prove that the external integrations
work; perform the authenticated Sonos and persistence checks separately.

To rotate the GHCR pull token, issue a replacement with the same minimum read
access, update the GitHub secret, and deploy a real image with
`bootstrap=false` using the new token. Verify a fresh image pull and health
before revoking the old token. Updating the GitHub secret alone does not
update Container Apps; the next successful release or an explicit real-image
deployment must apply it.
