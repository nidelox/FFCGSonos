# Tasks

## 1. Azure infrastructure

- [x] 1.1 Add parameterized Bicep for stable storage, private state/connection/key containers, Key Vault and the Data Protection key; compile and lint it, verify resource names and secure parameters/outputs, and document provisioning and data-retention requirements; commit.
- [x] 1.2 Add the Container Apps environment, logging, app, system identity, ingress, scaling, production settings, private GHCR pull configuration, and Blob/Key Vault role assignments; compile and lint the templates and verify the resulting resource properties and actual application-required role scopes; commit.
- [x] 1.3 Document and verify the staged bootstrap sequence, including existing Entra outputs, role-assignment permissions, Key Vault secret entry, callback/SPA registration, RBAC propagation, and non-destructive repeat deployment; commit.

## 2. Automated delivery

- [x] 2.1 Add GitHub Actions validation and build/publish/deploy on `master`, using OIDC for Azure, the configured private GHCR repository, frontend build arguments, an immutable image digest, and safeguards against stale releases; verify workflow syntax, permissions, trigger, failure propagation, and digest handoff; commit.
- [x] 2.2 Configure secure runtime registry credentials and deployment readiness checks; verify missing credentials or failed readiness report failure, and document GitHub variables, federation, pull credential setup and rotation; commit.

## 3. Integration

- [x] 3.1 Run applicable template and workflow validation, API tests, frontend tests, lint, and production build; verify documented commands and configuration match the implementation, then commit.

  Validation passed: 61 API tests, 29 frontend tests, 15 browser tests, frontend lint and production build, Bicep build/lint, workflow structure and shell checks, and readiness tests. The installed Bicep CLI reports BCP081 warnings because it lacks type information for the selected API versions. Frontend lint and build report existing warnings.
- [x] 3.2 Where Azure, GHCR, Entra, and Sonos access are available, verify first deployment, HTTPS health, authenticated access, private image pull, unchanged redeployment, protected connection persistence across restart, and rollback to a prior digest; otherwise explicitly document which live checks remain unverified and why; commit.

  Not verified live: first Azure deployment and HTTPS health, Entra-authorized access, private GHCR image pull, repeat deployment, connection persistence across restart, and rollback to an earlier digest. An actual deployment was not authorized, and the required registry credentials and Sonos integration/test access were not supplied. The readiness checks were exercised with deterministic mocks instead.
