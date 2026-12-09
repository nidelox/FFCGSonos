# Design

## Context

The repository contains OpenSpec configuration but no application or existing specs. See the proposal for motivation and scope. The office controller has two distinct trust relationships: employees authenticate with Entra ID, while the backend uses a shared Sonos authorization to act on the office household.

## Goals / Non-Goals

**Goals:**

- Keep Sonos credentials server-side while making the app usable remotely.
- Enforce controller and administrator permissions in the backend.
- Recover from stale group IDs, external changes, token expiry and service errors.
- Run the container on Azure without requiring high availability.

**Non-Goals:**

- Provide a music catalogue, Spotify search, playlist management, group membership editing or hosting infrastructure.
- Require every employee to authorize the Sonos account.

## Decisions

### Separate frontend, API and external credentials

Use a React single-page application with MSAL and a C# ASP.NET Core API using Microsoft.Identity.Web. Serve the built frontend and API from the same container and origin. The frontend obtains an Entra access token for this API, not an ID token, and the API validates its signature, issuer, audience, expiry and expected delegated scope. HTTPS is required in deployment.

The API makes Sonos requests using its own shared Sonos bearer token. Sonos credentials never reach the frontend. Direct browser-to-Sonos calls were rejected because token exchange and refresh require a client secret.

### Azure hosting

Target Azure Container Apps with external HTTPS ingress and single-revision mode. Configure ingress to enforce HTTPS and forward traffic to the container's HTTP port 8080. The API enables HTTPS redirection only in Development; production relies on the ingress TLS boundary rather than interpreting forwarded scheme headers or redirecting behind TLS termination. Configure a maximum of one replica per revision and initially allow scale-to-zero; cold-start delays and downtime are acceptable trade-offs. Use the HTTPS application URL for the public Sonos OAuth redirect. Build one container image containing the API and frontend assets. Azure App Service for Containers is a viable web-focused alternative, but Container Apps provides a managed container host and scale-to-zero without managing a Kubernetes cluster.

Single-revision mode can briefly run old and new revisions at the same time during an update, despite the per-revision replica limit. Application state and credential updates must therefore remain safe during overlap and restarts. Multiple replicas for availability or throughput are not a goal.

### Explicit controller and administrator authorization

Use separate Entra app roles for playback controllers and connection administrators, assigned to users or appropriate Entra groups. The API checks roles on each operation; the UI also adapts to them but is not an authorization boundary. Require the controller role for playback and the administrator role for Sonos setup; an administrator who also needs playback receives both. This avoids relying on unfiltered tenant membership or fragile group-claim handling. App registrations, assignments and consent are prerequisites, not resources provisioned by this change.

### Shared Sonos connection and household

Use Sonos authorization code flow from an administrator-only initiation endpoint. The backend generates a short-lived, single-use state value bound to the initiating browser, validates the HTTPS callback and exchanges the code server-side. It rejects invalid, expired or replayed state. Support the publicly routable HTTPS redirect required by Sonos; protect the callback transaction even though Sonos redirects the browser without an Entra bearer header.

After authorization, discover households. Select the sole household automatically or have the administrator choose one when multiple are returned. Stage the new authorization until selection succeeds so a cancelled or failed reconnect does not replace the working connection. Persist one connection and selected household; securely protect credentials at rest and restrict access to the application. Refresh tokens server-side, persist any replacement tokens atomically, and coordinate concurrent refreshes. A failed permanent refresh signals administrator reconnection; transient failures remain distinct.

Persist the encrypted Sonos authorization in Azure Blob Storage, and persist the ASP.NET Core Data Protection key ring in a separate blob protected with an Azure Key Vault key. Store the Sonos client secret in Key Vault. Use the container app's managed identity and least-privilege access to both services; retain older Key Vault key versions needed to decrypt existing data. The container filesystem is not the durable store.

Use a renewable blob lease to serialize connection replacement and token refresh across overlapping revisions, with conditional writes and explicit handling of lease loss. Store short-lived OAuth transactions in shared durable storage and consume them atomically so callbacks remain valid across restarts or revision switches without permitting replay. On Windows development machines, a protected local store and an OS-protected key ring are acceptable. Never commit secrets.

### Existing groups and polling

Discover groups and players from the selected household and control the chosen group with the Sonos cloud API. Treat group IDs as ephemeral; refresh the list on group-not-found or gone responses and require a new selection if necessary. Query playback metadata and group volume for the selected group; do not infer success from a command request alone.

For the first version, fetch immediately when a group is selected or the page becomes visible, then poll every 15 seconds while the page is visible. Refresh after commands, back off from 30 to 120 seconds after consecutive failures, and honor a longer Sonos `Retry-After` value. Keep the last known playback visible but mark it stale when a refresh fails. This avoids requiring a second public webhook endpoint, subscription renewal and event signature validation in the initial release. Sonos event subscriptions remain a future option if polling is insufficient.

## Risks / Trade-offs

- [Sonos cloud or network outage] -> Show unavailable or stale state, distinguish temporary failures from reauthorization, and do not claim commands succeeded.
- [Shared office control can disrupt colleagues] -> Restrict membership, show the selected group and avoid changing grouping or loading new content.
- [Concurrent users or other Sonos apps change state] -> Refresh after commands and poll; show the latest obtained state rather than assuming a command remains authoritative.
- [Broad Sonos authorization scope] -> Limit connection management to administrators and protect tokens; document that the scope grants broader permissions than the UI exposes.
- [Sonos source capabilities differ] -> Surface rejected or unsupported operations rather than promising every skip works.
- [Spotify commercial use] -> Search and selection are deferred; evaluate licensing and service/API terms before a later music-selection feature.
- [Scale-to-zero and single replica] -> Accept cold starts and downtime; the application must not depend on in-memory authorization state.
- [Revision overlap] -> Coordinate authorization updates with a shared lease and test concurrent refresh and reconnect; fail safely if coordination or storage is unavailable.

## Migration Plan

This is a new application. Separately provision Container Apps, Blob Storage, Key Vault and managed-identity permissions, and configure Entra app registrations, Sonos credentials and the public HTTPS redirect. Deploy the container, then have an administrator authorize and select the office household. Validate with an authorized controller and a denied user. Roll back to a previous revision if needed without deleting the persistent connection or key material. Provisioning and actual deployment are outside this change.

## Open Questions

- Which Azure region, resource sizing and networking configuration will be used?

## References

- [Sonos authorization](https://docs.sonos.com/docs/authorize)
- [Sonos discovery](https://docs.sonos.com/docs/discover)
- [Sonos control API](https://docs.sonos.com/docs/control)
- [Microsoft identity platform API authorization](https://learn.microsoft.com/entra/identity-platform/scenario-protected-web-api-verification-scope-app-roles)
- [Azure container hosting options](https://learn.microsoft.com/azure/container-apps/compare-options)
- [Container Apps revisions](https://learn.microsoft.com/azure/container-apps/revisions)
- [Data Protection key storage](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers)
- [Blob Storage concurrency](https://learn.microsoft.com/azure/storage/blobs/concurrency-manage)
