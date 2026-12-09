# Office Sonos Controller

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

## Build and run the container

From the repository root:

```powershell
docker build -t office-sonos-controller:local .
docker run --rm -p 8080:8080 `
  -e AzureAd__TenantId="<tenant-id>" `
  -e AzureAd__ClientId="<api-app-client-id>" `
  -e AzureAd__Audience="api://<api-app-client-id>" `
  office-sonos-controller:local
```

The container serves the React application at `http://localhost:8080` and API
health at `http://localhost:8080/health`. In Azure, terminate HTTPS at the
Container Apps ingress and expose only the HTTPS ingress publicly.
