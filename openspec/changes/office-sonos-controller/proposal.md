# Proposal

## Why

Selected employees need a simple, remotely accessible way to control the office Sonos system without sharing the Sonos account credentials.

## What Changes

- Add a React web application and a C# backend protected by Microsoft Entra ID.
- Package the application for Azure Container Apps, with a single replica per revision and scale-to-zero as the initial hosting target.
- Limit playback access to designated employees and Sonos account connection management to designated administrators.
- Connect one shared office Sonos account through the Sonos cloud authorization flow.
- Show available existing speaker groups and current playback information, and provide play, pause, skip, volume and mute controls where supported.
- Surface connection, authorization and command failures to users.
- Defer Spotify search, choosing new music, changing group membership, scheduling, and deployment infrastructure.

## Capabilities

### New Capabilities

- `office-access`: Sign-in and authorization for office controllers and connection administrators.
- `sonos-connection`: Administrator-managed authorization and durable connection to the shared Sonos account.
- `sonos-playback-control`: Selection and control of existing Sonos groups, playback state and volume.

### Modified Capabilities

None.

## Impact

- This is a greenfield application; the repository currently contains no application code or existing capability specs.
- Introduces a React frontend, ASP.NET Core API, Entra app configuration, secure persistent Sonos credential storage, and the Sonos Control API.
- Requires a Sonos developer integration, a Sonos account authorized for the office system, Entra tenant administration, and a publicly routable HTTPS OAuth redirect.
- Targets Azure Container Apps, Azure Blob Storage, Azure Key Vault and managed identity; Azure resource provisioning and deployment remain out of scope.
