# Office Sonos Entra IaC

This Bicep project creates the single-tenant Microsoft Entra app registrations
used by the Office Sonos API and React SPA. It creates no Azure hosting,
networking, storage, or other Azure resources.

## What it configures

- An API app registration with the `access_as_user` delegated scope.
- The `Sonos.Controller` and `Sonos.Administrator` user app roles.
- A SPA app registration with the API scope in its requested permissions.
- Service principals for both registrations.
- Optional group-to-role assignments from the `controllerGroupObjectIds` and
  `administratorGroupObjectIds` parameters.
- Tenant-wide admin consent for `access_as_user`, enabled by default.
- Outputs for the API audience, SPA scope, client IDs, and tenant ID.

The API identifier URI is `api://<tenant-id>/office-sonos-entra` by default.
This tenant-specific format avoids depending on the API client ID before the
registration exists. The API requests v1.0 access tokens so the token audience
matches this identifier URI.

## Prerequisites

- Azure CLI with Bicep CLI 0.36.1 or later.
- A Microsoft Entra tenant and an existing Azure resource group to host the
  deployment record. The template does not create resources in that group.
- An account authorized to create and update app registrations and service
  principals. Granting tenant-wide consent requires
  `DelegatedPermissionGrant.ReadWrite.All`; group role assignment requires
  `AppRoleAssignment.ReadWrite.All` and `Application.Read.All`. The tenant may
  also require an administrator to consent to these Microsoft Graph permissions.

## Configure and deploy

1. Edit `main.bicepparam` before deployment:
   - Add the deployed SPA origin to `spaRedirectUris` (keep the localhost URI
     if it is needed for local development).
   - Add the Entra group object IDs to the corresponding role arrays. Leave
     either array empty if that role will be assigned separately.
   - Set `grantTenantWideConsent` to `false` if consent will be granted
     separately in the Entra admin center.
2. Sign in to the correct tenant and select the subscription containing the
   existing deployment resource group:

   ```powershell
   az login --tenant <tenant-id>
   az account set --subscription <subscription-id>
   ```
3. Deploy from this directory:

   ```powershell
   az deployment group create `
     --resource-group <existing-resource-group> `
     --template-file .\main.bicep `
     --parameters .\main.bicepparam
   ```

The resource group is only the ARM deployment scope; no Azure resources are
created there. No deployment command is included in this project, and this
template must not be deployed until its parameters and required permissions have
been reviewed.

## Connect the application configuration

Read the deployment outputs with:

```powershell
az deployment group show `
  --resource-group <existing-resource-group> `
  --name <deployment-name> `
  --query properties.outputs `
  --output json
```

Configure the API with the output `tenantId`, `apiClientId`, and `apiAudience` as
`AzureAd__TenantId`, `AzureAd__ClientId`, and `AzureAd__Audience`. Set
`AzureAd__ApiScope` to `access_as_user`.

Configure the SPA with `tenantId`, `spaClientId`, and `apiScope` as
`VITE_ENTRA_TENANT_ID`, `VITE_ENTRA_CLIENT_ID`, and `VITE_ENTRA_API_SCOPE`.
These identifiers and scope values are not secrets.

Users need the appropriate app role. `Sonos.Controller` grants playback access;
`Sonos.Administrator` grants administration. The roles are independent, so
users who need both capabilities must receive both roles.
