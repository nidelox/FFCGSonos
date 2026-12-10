# Proposal

## Why

The application documents its Azure prerequisites, but its hosting and durable security resources must currently be assembled manually. Repeatable infrastructure and delivery are needed to deploy updates consistently without exposing credentials or losing the shared Sonos connection.

## What Changes

- Add Bicep for the documented Azure Container Apps deployment, durable Blob Storage, Key Vault, managed identity, and required access assignments.
- Reuse the existing Entra registrations and an existing private GitHub Container Registry (GHCR) image repository rather than creating replacements.
- Add a GitHub Actions workflow that builds and publishes the application image and deploys changes pushed to `master`.
- Document provisioning, one-time identity and secret setup, deployment, verification, and recovery.
- Preserve the existing same-origin SPA/API, HTTPS ingress, scaling, and persistent connection behavior.

## Capabilities

### New Capabilities

- `azure-deployment`: Repeatable provisioning, secure configuration, automated delivery, and verification of the Azure-hosted application.

### Modified Capabilities

None.

## Impact

- New Azure Bicep templates, deployment configuration, GitHub Actions workflow, and operator documentation.
- Requires an Azure subscription and permissions, existing Entra registrations, a private GHCR repository and credentials, a Sonos integration, and GitHub-to-Azure authentication.
- No intended changes to application APIs, playback behavior, or existing Entra registration ownership.
