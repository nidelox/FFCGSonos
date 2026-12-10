# Spec Delta

## Purpose

Provide repeatable and secure provisioning and delivery of the Office Sonos application to Azure.

## ADDED Requirements

### Requirement: Repeatable Azure provisioning
The deployment SHALL provision the Azure hosting and persistence resources required by the application using parameterized Bicep, without replacing the existing Entra registrations or private image registry.

#### Scenario: Initial provisioning
- **WHEN** an operator supplies valid deployment parameters and required permissions
- **THEN** the deployment provisions the Container Apps environment and app, Blob Storage, Key Vault, and required access assignments.

#### Scenario: Repeat provisioning
- **WHEN** an operator redeploys unchanged parameters
- **THEN** the deployment preserves existing Sonos connection data and Data Protection keys.

### Requirement: Secure application hosting
The deployed application SHALL expose the SPA and API on the same HTTPS origin and use the documented Container Apps scaling and managed identity configuration.

#### Scenario: External request
- **WHEN** a user accesses the deployed application
- **THEN** the SPA and API are available through the same HTTPS origin and insecure ingress is disabled.

#### Scenario: Revision deployment
- **WHEN** a new application revision is deployed
- **THEN** single-revision mode is configured with a minimum of zero and maximum of one replica per revision.

### Requirement: Protect persistent state and secrets
The deployment SHALL configure managed-identity access to durable authorization state, encrypted connection data, Data Protection keys, and the Sonos client secret without placing credentials in source control or deployment outputs.

#### Scenario: Application startup
- **WHEN** the provisioned app starts with the documented secret and identity prerequisites satisfied
- **THEN** it can access the required Blob containers and Key Vault key and secret without storage connection strings or a Sonos secret in its environment.

#### Scenario: Redeployment or restart
- **WHEN** the app restarts or is redeployed
- **THEN** it can continue using the existing protected connection and Data Protection key material.

### Requirement: Automated image delivery
The delivery workflow SHALL build and publish an image to the existing private GHCR repository and deploy that exact image to Azure after a push to `master`.

#### Scenario: Successful push and deployment
- **WHEN** a push to `master` passes the workflow's validation and deployment succeeds
- **THEN** the resulting revision uses the image built for that commit and its frontend is configured for the intended Entra tenant, SPA, and API scope.

#### Scenario: Failed build or deployment
- **WHEN** validation, image publication, deployment, or the post-deployment check fails
- **THEN** the workflow reports failure rather than reporting a successful release.

### Requirement: Secure pipeline and registry authentication
The delivery workflow SHALL authenticate to Azure without a long-lived Azure client secret and SHALL provide private GHCR pull access without exposing registry credentials in logs or outputs.

#### Scenario: Private image pull
- **WHEN** Container Apps starts a revision from the private GHCR repository
- **THEN** it authenticates using securely provisioned pull credentials.

#### Scenario: Missing access
- **WHEN** Azure federation or registry permissions are missing or invalid
- **THEN** the deployment fails visibly and does not report a successful release.

### Requirement: Operational deployment guidance
The project SHALL document prerequisites, bootstrap ordering, deployment parameters, manual external configuration, verification, secret rotation, and rollback without deleting persistent connection or key material.

#### Scenario: First deployment
- **WHEN** an operator follows the documented bootstrap procedure
- **THEN** they can configure the Azure identity, private registry access, Sonos secret, Entra redirect origin, and Sonos callback before verifying the application.

#### Scenario: Recovery from a failed release
- **WHEN** an operator follows the documented rollback procedure
- **THEN** they can restore a previously built image without deleting the persistent connection or Data Protection keys.
