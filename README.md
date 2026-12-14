# Office Sonos Controller

## Microsoft Entra setup

Use separate single-tenant app registrations for the API and the React single-page
application (SPA).

For Bicep provisioning, see [office-sonos-entra](office-sonos-entra/README.md).
That template uses a tenant-specific API identifier URI; use its `apiAudience`
and `apiScope` outputs instead of the client-ID-based URI described in the manual
steps below.

### Register and configure the API

1. In the API app registration, open **Expose an API** and set the Application ID
   URI to `api://<api-app-client-id>`.
2. Add a delegated scope named `access_as_user`. The full scope value used by the
   SPA is `api://<api-app-client-id>/access_as_user`.
3. Add two app roles, both enabled and assignable to **Users/Groups**. Their
   values must be `Sonos.Controller` and `Sonos.Administrator`.

### Register and configure the SPA

1. Add the **Single-page application** platform and register
   `http://localhost:5173` as a redirect URI for local development. Add the
   deployed application origin as a redirect URI when hosting the container.
2. Under **API permissions**, add the API's delegated `access_as_user` permission.
   Grant tenant-wide admin consent if required by the tenant's consent policy.
3. In the API's **Enterprise applications** entry, assign users or groups the
   `Sonos.Controller` role for playback access. Assign administrators
   `Sonos.Administrator`; administrators who also use playback must receive both
   roles.

The API requires the `access_as_user` scope and the appropriate role on each
request. `Sonos.Controller` protects playback access and `Sonos.Administrator`
protects administration; neither role implies the other. The API authorization
tests verify the scope, audience, and separate role requirements.

For local development, set `AzureAd__TenantId` to the tenant ID,
`AzureAd__ClientId` to the **API** app client ID, and
`AzureAd__Audience` to `api://<api-app-client-id>`. In
`client\.env.local`, set `VITE_ENTRA_TENANT_ID` to the same tenant ID,
`VITE_ENTRA_CLIENT_ID` to the **SPA** app client ID, and
`VITE_ENTRA_API_SCOPE` to the full delegated scope URI above. These IDs and
scope values are not secrets; never put client secrets or access tokens in the
frontend configuration.

## Local development

Requirements: .NET 10 SDK, Node.js 24 or later, and npm.

### Start the API

In PowerShell, from the repository root:

```powershell
dotnet dev-certs https --trust
dotnet user-secrets init --project src\OfficeSonos.Api
$env:AzureAd__TenantId = "<tenant-id>"
$env:AzureAd__ClientId = "<api-app-client-id>"
$env:AzureAd__Audience = "api://<api-app-client-id>"
dotnet run --project src\OfficeSonos.Api --launch-profile https
```

The API listens at `https://localhost:7098` (and `http://localhost:5264`). The
development certificate is trusted by local browsers and tools. Add local-only
credentials with `dotnet user-secrets set "Sonos:ClientSecret" "<secret>"
--project src\OfficeSonos.Api`; do not put credentials in checked-in settings.
The checked-in Entra IDs are non-secret development placeholders. Replace them
with your tenant ID, API client ID and audience for sign-in to work.

### Start the React app

In a second PowerShell terminal:

```powershell
Copy-Item client\.env.example client\.env.local
Push-Location client
npm ci
npm run dev
Pop-Location
```

Vite runs at `http://localhost:5173` and proxies `/api` requests to the HTTPS
API. If the API uses a different local URL, change
`VITE_API_PROXY_TARGET` in the ignored `client\.env.local` file.

### Sonos HTTPS callback

Sonos must be able to reach the OAuth callback over public HTTPS; `localhost`
is not reachable by Sonos. For local OAuth testing, run an HTTPS tunnel to
`http://localhost:5173`. Register the tunnel URL with the Sonos developer
integration using the callback path `/api/sonos/callback`, and set the API's
`Sonos__RedirectUri` environment variable to that exact HTTPS callback URL
before starting the API. The Vite `/api` proxy forwards the callback to the
backend. Keep tunnel URLs and all credentials in local environment settings,
not in source control.

The API also needs the Sonos integration client ID and secret, plus a shared
Azure Blob container for OAuth state. In local development, start Azurite and
set these values with user secrets:

```powershell
dotnet user-secrets set "Sonos:ClientId" "<sonos-client-id>" --project src\OfficeSonos.Api
dotnet user-secrets set "Sonos:ClientSecret" "<sonos-client-secret>" --project src\OfficeSonos.Api
dotnet user-secrets set "Sonos:RedirectUri" "<public-https-callback-url>" --project src\OfficeSonos.Api
dotnet user-secrets set "Sonos:AuthorizationState:ConnectionString" "UseDevelopmentStorage=true" --project src\OfficeSonos.Api
```

In Azure, configure `Sonos:AuthorizationState:BlobServiceUri` to the storage
account's HTTPS Blob endpoint and grant the app's managed identity access to
the configured container. The API stores only hashed state and browser-binding
values in short-lived transaction blobs; each callback consumes its transaction
conditionally so concurrent or replayed callbacks cannot both succeed.

### Connect the office Sonos account

Assign the `Sonos.Administrator` app role to the account that will manage the
shared Sonos connection. This role is separate from `Sonos.Controller`; an
administrator who will also use playback must be assigned both roles. Sign in
to the application with the administrator account and use **Connect Sonos** or
**Reconnect Sonos** in the connection panel. Controllers can open it with
**Menu** > **Sonos connection**; an administrator without controller access
sees connection management directly. Setup, authorization errors, and household
selection also appear automatically when they need attention. Use **Menu** >
**Sign out** to end the application session. The administrator role does not
grant playback access; assign the separate controller role when the same person
also needs to use playback. The browser is redirected to Sonos for consent, then
returned to the application to discover households. If Sonos returns more than
one household, select the office household to finish. A failed or cancelled
flow does not replace an existing connection.

Controllers can choose or refresh the speaker group under **Menu**. The player
shows the selected group's name; if a choice is required, **Choose speaker
group** opens the menu. The selection is remembered for the signed-in account
when browser storage is available.

The connection panel reports when setup is needed, which household is connected,
when the Sonos authorization must be renewed by an administrator, or when
Sonos/storage is temporarily unavailable. For local setup, first configure the
Sonos integration client ID, secret and public HTTPS callback URL described
above; in Azure, also configure the managed identity, Blob Storage, Data
Protection and Key Vault settings. The authorization callback must be registered
with Sonos as `https://<application-host>/api/sonos/callback`.

In Development, the connection is stored as protected data under the current
user's local application-data directory, and Data Protection uses its normal
local key ring. On Windows, the key ring is protected by DPAPI. In Azure, use
the system-assigned managed identity and configure durable connection storage,
Data Protection, and the Sonos client secret:

```text
Sonos:AuthorizationState:BlobServiceUri=https://<storage-account>.blob.core.windows.net
Sonos:Connection:BlobServiceUri=https://<storage-account>.blob.core.windows.net
DataProtection:KeyBlobUri=https://<storage-account>.blob.core.windows.net/<key-container>/dataprotection.xml
DataProtection:KeyVaultKeyUri=https://<vault>.vault.azure.net/keys/<key-name>
KeyVault:VaultUri=https://<vault>.vault.azure.net
KeyVault:SonosClientSecretName=sonos-client-secret
Sonos:ClientId=<sonos-client-id>
Sonos:RedirectUri=https://<application-host>/api/sonos/callback
```

The connection uses the `office-sonos-connections` container by default and is
encrypted with ASP.NET Core Data Protection before it is written. The key ring
is stored in the separate `dataprotection.xml` blob and encrypted with the
versionless Key Vault key identifier. Keep older Key Vault key versions enabled
so previously written keys remain decryptable. Do not configure
`Sonos:ClientSecret` in Azure; the API loads it from the named Key Vault secret.
Grant the managed identity **Storage Blob Data Contributor** on the state,
connection, and Data Protection blobs/containers, **Key Vault Secrets User**
for the Sonos secret, and **Key Vault Crypto User** for the Data Protection
key. Production rejects connection-string credentials and requires the durable
Blob and Key Vault settings at startup. Create the container referenced by
`DataProtection:KeyBlobUri` before starting the API; the API creates its
authorization-state and connection containers when needed.

## Playback controls and operational recovery

Playback is limited to existing groups in the selected office household. The
player restores the group you last selected on this browser for your signed-in
account. If it is unavailable, the player selects the only available group or
asks you to choose when several exist. Selecting a group does not start playback.
Browser storage failures are logged and group selection remains available.

Select a group to view its playback state, available track metadata, volume and
mute state. The controls can play, pause, skip to the previous or next track, set
volume from 0 to 100, and mute or unmute. Skip and pause controls are disabled
when Sonos reports that the current source does not support them; Sonos may
still reject a command, in which case the controller reports the failure and
does not show it as successful. The app does not search for or start music,
change group membership, or schedule playback.

Progress shows elapsed and total time when Sonos supplies both. The slider can
seek only when the source explicitly supports it; otherwise it is read-only.
Seek results are refreshed from Sonos, and failures or stale information are
shown rather than presented as confirmed.

Use **Room controls** to view the rooms in the selected group. Drag a room's
slider and release it to apply the volume (keyboard changes apply on key
release), or use the round speaker button to mute or unmute it. The group
volume slider works the same way. Playback controls are round icon buttons for
previous, play or pause, and next.
Fixed-volume rooms cannot be adjusted but can still be muted. Unavailable rooms
show an error; room state is refreshed while the panel is open and the page is
visible. Group volume and mute remain separate controls.

Group IDs can change when speakers are regrouped. If a selected group
disappears, the controller refreshes the group list and selects the sole remaining
group, asks for a choice, or reports that no groups are available. Playback is refreshed when a group is selected and after
each command, then polled every 15 seconds while the page is visible. On
successive failures, polling backs off to 30, 60 and at most 120 seconds; it
also honors a longer Sonos `Retry-After` value. The last known playback remains
visible when available during an outage and is marked as potentially stale
until a refresh succeeds.

For recovery, an administrator should use **Connect Sonos** when initial setup
is missing or **Reconnect Sonos** when the authorization requires renewal,
opening **Menu** > **Sonos connection** if necessary. If
multiple households are returned, select the office household. A failed
reconnection does not replace the existing connection. For temporary Sonos
rate limits or outages, let automatic retries continue or retry after the
service recovers. If connection status or authorization storage is unavailable,
check Blob Storage and Key Vault availability, the managed identity's role
assignments, and the configured resource URIs before retrying. Do not delete
the connection blob or Data Protection key blob during recovery; retain older
Key Vault key versions needed to decrypt existing data. Employees need the
`Sonos.Controller` role to use playback; administrators need `Sonos.Administrator`
to manage the shared account, and the roles are independent.

## Live office smoke test prerequisites

A live test requires an Entra tenant with the API and SPA registrations configured
as described above, the delegated `access_as_user` permission consented, and
test accounts assigned the required app roles. The administrator account needs
`Sonos.Administrator`; the employee account needs `Sonos.Controller`. Assign both
roles if one account will exercise both flows.

The Sonos developer integration must have a client ID and secret, and its
registered redirect URI must exactly match the publicly reachable HTTPS
`/api/sonos/callback` URL. The shared Sonos account must be able to authorize
access to the office household. Configure the Sonos credentials and persistent
authorization/connection storage in the running environment before testing;
see the setup sections above.

After setup, sign in as the administrator, connect the shared account, and select
the office household if prompted. Then sign in as a controller, confirm the
office groups and playback state are visible, and verify supported controls on
an appropriate test group. Confirm a user without either role is denied and
that a revoked Sonos authorization is reported as requiring administrator
reconnection.

## Frontend tests

From `client`, run `npm test`, `npm run lint`, and `npm run build`. For the
deterministic browser tests, install Chromium once with
`npx playwright install chromium --only-shell`, then run `npm run test:e2e`.
The browser suite uses a separate test-only Vite configuration with simulated
authentication and API responses; it does not exercise a live Sonos system.

## Azure Container Apps prerequisites

For the Azure infrastructure and staged bootstrap procedure, see
[ffcg-office-sonos](ffcg-office-sonos/README.md).

Configure external ingress on container port `8080`, terminate HTTPS at the
ingress, and disable insecure HTTP. The image listens on HTTP port `8080`; the
API enables HTTPS redirection only in Development, so production relies on the
ingress to enforce HTTPS rather than redirecting behind TLS termination. Route
the SPA and `/api` requests to the same app origin. Register that HTTPS origin as
the SPA redirect URI and the full
`https://<application-host>/api/sonos/callback` URL with the Sonos integration.

Use single-revision mode, set the minimum replica count to `0` and the maximum
to `1` per revision, with 0.25 vCPU and 0.5 GiB per replica. A scheduled rule
targets one replica on weekdays from 08:00 to 18:00 `Europe/Stockholm` time;
HTTP requests can still start a replica outside those hours. Scale-to-zero can
add cold-start delay. During a revision update, old and new revisions may overlap
briefly, so keep the shared connection, OAuth state and Data Protection keys in
the durable storage described above; do not rely on container-local files.

Enable the system-assigned managed identity. Configure the `AzureAd` tenant ID,
API client ID and audience; `Sonos:ClientId` and the HTTPS `Sonos:RedirectUri`;
and the Blob Storage, Data Protection and Key Vault settings from the connection
setup section. Set these as Container Apps environment values (use `__` in place
of `:` in environment variable names). Keep the Sonos client secret in Key Vault;
do not set `Sonos:ClientSecret` in the container. Grant the identity the Blob
Storage and Key Vault roles listed above. Pre-create the container that holds
`DataProtection:KeyBlobUri`; the API creates its authorization-state and
connection containers when needed.

## Build and run the container

From the repository root:

```powershell
docker build `
  --build-arg VITE_ENTRA_TENANT_ID="<tenant-id>" `
  --build-arg VITE_ENTRA_CLIENT_ID="<spa-app-client-id>" `
  --build-arg VITE_ENTRA_API_SCOPE="api://<api-app-client-id>/access_as_user" `
  -t office-sonos-controller:local .
docker run --rm -p 8080:8080 `
  -e ASPNETCORE_ENVIRONMENT=Development `
  -e AzureAd__TenantId="<tenant-id>" `
  -e AzureAd__ClientId="<api-app-client-id>" `
  -e AzureAd__Audience="api://<api-app-client-id>" `
  office-sonos-controller:local
```

The container serves the React application at `http://localhost:8080` and API
health at `http://localhost:8080/health`. In Azure, terminate HTTPS at the
Container Apps ingress and expose only the HTTPS ingress publicly.
