# Tasks

## 1. Application foundations

- [x] 1.1 Scaffold the ASP.NET Core API, React app and their test projects; verify both applications build and the test runners execute.
- [x] 1.2 Add configuration and local run instructions for the frontend, API and HTTPS callback without checked-in secrets; verify the documented local startup commands.
- [x] 1.3 Package the frontend assets and API in one container image; verify the image builds and serves both the app and API.

## 2. Office access

- [x] 2.1 Configure Entra token validation, the API scope and separate controller and administrator role policies; verify missing, invalid, wrong-audience and insufficient-role tokens are rejected by API tests.
- [x] 2.2 Add React sign-in, API token acquisition and access-denied handling; verify signed-out, authorized and denied UI states with frontend tests.
- [x] 2.3 Document Entra app registrations, delegated scope, role assignments and consent; verify the documented settings correspond to the API authorization tests.

## 3. Sonos connection

- [x] 3.1 Implement administrator-only Sonos authorization initiation and callback with short-lived, browser-bound, atomically consumed shared state; verify successful, cancelled, expired, mismatched, replayed and restart-spanning flows with tests.
- [x] 3.2 Implement Sonos household discovery and administrator selection, staging replacement connections until complete; verify single, multiple, failed and cancelled authorization paths preserve the correct connection.
- [x] 3.3 Persist the encrypted connection and Data Protection key ring in separate Azure blobs, protect keys and the Sonos client secret with Key Vault, and access Azure using managed identity; verify restart recovery, protected contents and missing or invalid configuration.
- [x] 3.4 Implement server-side token refresh and connection replacement with blob-lease coordination and conditional writes across overlapping revisions; verify concurrent operations, lease loss, token replacement, revocation and transient errors with tests.
- [x] 3.5 Add administrator connection and household selection UI, connection status and setup documentation; verify role restrictions and the complete setup flow with mocked Sonos responses.

## 4. Playback control

- [x] 4.1 Implement authorized API operations for existing groups, playback state and metadata, group volume, play, pause and skips; verify group targeting, valid and invalid volume, unsupported commands and Sonos failures with tests.
- [x] 4.2 Handle vanished groups, stale state, rate limits and Sonos outages explicitly; verify refresh and error responses with mocked Sonos calls.
- [x] 4.3 Build the group selector, now-playing display, playback and volume controls; verify missing metadata, command errors and state changes with frontend tests.
- [x] 4.4 Poll while the controller is active, refresh after commands and back off on failures; verify external changes appear after a successful refresh and unavailable data is marked stale.
- [x] 4.5 Document supported controls, Sonos limitations, secure storage prerequisites and operational recovery; verify the documented setup matches the implemented behavior.

## 5. End-to-end verification

- [x] 5.1 Exercise administrator connection, employee sign-in, group selection and playback controls against mocked external services; verify unauthorized users and expired Sonos authorization cannot perform protected operations.
- [x] 5.2 Run the frontend and backend builds and relevant test suites; record any external Entra or Sonos setup required for a live office smoke test.
- [x] 5.3 Document Container Apps ingress, scale-to-zero, one replica per revision, Azure storage, Key Vault and managed-identity prerequisites; configure and test production HTTPS behavior behind TLS-terminating ingress, and verify the documented configuration against the container and application configuration.
