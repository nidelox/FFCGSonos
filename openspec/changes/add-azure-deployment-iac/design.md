# Design

## Context

The existing Entra Bicep owns the API and SPA registrations but no Azure hosting. The Dockerfile builds the Vite SPA with tenant, SPA client ID, and API scope at image build time, then serves it alongside the .NET API on port 8080. Production uses a system-assigned identity, Blob-backed OAuth state and connection storage, and a Blob-backed Data Protection key ring protected by a versionless Key Vault key. See the proposal and deployment spec for scope and requirements.

## Goals / Non-Goals

**Goals:**
- Make first deployment and subsequent releases reproducible without replacing existing identity registrations or the registry.
- Keep runtime state durable across revisions, restarts, and rollback.
- Make prerequisites, sequencing, and external setup explicit.

**Non-Goals:**
- Provisioning or managing the existing Entra registrations, Sonos account, GHCR repository, or user assignments.
- Introducing a separate frontend host, new database, multi-region failover, or automated Sonos account authorization.

## Decisions

### Resource-group Bicep with persistent resource ownership

Use a parameterized resource-group deployment for the Container Apps environment and app, its logging workspace, storage account and three private containers, and an RBAC-enabled Key Vault with a Data Protection key. Create the app's system-assigned identity and grant Blob Data Contributor at the scope needed by the application's container-creation behavior, plus Key Vault Secrets User and Crypto User at appropriate scopes. Configure all production settings using the existing application keys. Pre-create the Data Protection container, state container, and connection container. Keep storage, key ring, and key versions stable across redeployments. Use incremental deployment and stable resource names; never delete and recreate data resources as a normal release step.

This follows the documented hosting model and supports overlapping revisions. App Service or local container storage would diverge from the existing operational assumptions. Container-level role assignments alone must not be assumed sufficient if application code still calls `CreateIfNotExists` on the service; verify the exact required scope in implementation.

### Separate infrastructure bootstrap, external configuration, and release

Bootstrap creates durable resources and obtains the app's HTTPS hostname, then the operator configures the existing SPA redirect URI and the exact Sonos callback and supplies the Sonos secret directly to Key Vault. The app deployment and identity assignments must be ordered so an initially unready revision can recover after role propagation and external secret setup; document a deterministic retry/revision deployment and do not declare bootstrap successful until readiness is verified. Record output identifiers and endpoints, not credentials. The app uses the versionless key URI and the same hostname for callback and SPA origin.

Avoid provisioning Entra or Sonos credentials from the infrastructure deployment: their existing ownership and external permissions differ. Document required Azure resource-provider registration, deployment and role-assignment permissions, naming, region, and external setup.

### GitHub Actions and private GHCR

On pushes to `master`, validate the change, build the existing Dockerfile with the existing Entra output values, push to GHCR using the workflow's package permissions, and deploy the immutable image digest. Use GitHub OIDC federation and a narrowly scoped Azure deployment identity instead of a stored Azure client secret. Configure a separate, least-privilege GHCR read credential for Container Apps via a secure deployment input and Container Apps registry secret; the ephemeral GitHub Actions token is not suitable as a durable runtime pull credential. Document how to provision, restrict, rotate, and revoke it, and ensure it is not printed or passed through frontend build arguments. Only the three non-secret Vite identifiers are embedded at build time.

The workflow must explicitly sequence validation, push, deployment, and readiness checks, and fail on any error. Configure concurrency so older runs cannot overwrite newer releases. The health endpoint establishes basic service readiness, not proof of working Entra, Blob, Key Vault, or Sonos integration; document separate functional smoke tests. A manually initiated rollback redeploys a previously published digest without changing persistent resources.

### Validation and operations

Compile and lint Bicep and validate parameter and workflow structure without requiring live Azure. Exercise the workflow's authentication, image pull, RBAC, callback configuration, and protected-state preservation in a real test environment when credentials and Sonos access are available. Document `what-if` as an operator review step, plus readiness checks, secret rotation, rollback, and the fact that old Key Vault key versions must remain enabled.

## Risks / Trade-offs

- [Identity and RBAC propagation delay] → Provision assignments before checking readiness and document bounded retries and recovery; surface failures.
- [First deployment circular dependencies between hostname, registration, identity, and secrets] → Stage bootstrap and external setup explicitly, then redeploy and verify readiness.
- [Private GHCR credentials expire or lose package access] → Separate read-only runtime credentials from build credentials; document rotation and validate a cold image pull.
- [Incorrect deployment destroys or overwrites protected state] → Use stable names, incremental deployment, no secret values in outputs, and documented rollback that retains Blob contents and Key Vault key versions.
- [A green health check masks integration errors] → Require explicit authenticated and persistence smoke tests where the necessary accounts and Sonos hardware are available.
- [Scale-to-zero adds cold-start latency; single-revision updates can overlap] → Preserve the documented 0–1 replica configuration and use shared durable state.

## Migration Plan

1. Prepare an Azure resource group, GitHub OIDC federation and permissions, existing Entra outputs, private GHCR package permissions and pull credential, and Sonos integration.
2. Deploy persistent resources and application infrastructure incrementally; securely populate the Sonos secret and configure the external SPA and Sonos redirect URIs using the deployed HTTPS origin.
3. Configure GitHub Actions variables and secrets, push a validated image, deploy its digest, and verify health, authorization, Sonos connectivity, and state across a restart.
4. On failure, redeploy a known-good digest; retain storage and all required Key Vault key versions. Resolve failed permissions or secret configuration before retrying.
