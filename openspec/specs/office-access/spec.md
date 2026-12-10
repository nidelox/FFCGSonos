# office-access Specification

## Purpose

Restrict remote use of the office controller to authorized employees and protect connection administration.

## Requirements

### Requirement: Entra sign-in
The application SHALL require Microsoft Entra ID sign-in before a user can access office Sonos functionality.

#### Scenario: Anonymous visitor
- **WHEN** a visitor opens the controller without an authenticated session
- **THEN** the application prompts them to sign in and does not expose Sonos controls or data

### Requirement: Controller access
The backend SHALL allow Sonos playback operations only to explicitly designated users.

#### Scenario: Authorized employee
- **WHEN** a designated employee signs in and requests playback controls
- **THEN** the backend permits the request

#### Scenario: Unauthorized user
- **WHEN** a signed-in user without controller access calls a playback endpoint
- **THEN** the backend denies the request and the application communicates that access is not permitted

#### Scenario: Invalid API credential
- **WHEN** a request to a protected endpoint has a missing, expired, or invalid access token
- **THEN** the backend rejects the request without executing the operation

### Requirement: Administrator access
The backend SHALL restrict Sonos connection management to designated administrators.

#### Scenario: Controller attempts administration
- **WHEN** an authorized controller who is not a designated administrator attempts to connect or reconnect Sonos
- **THEN** the backend denies the operation

#### Scenario: Administrator manages connection
- **WHEN** a designated administrator initiates Sonos connection management
- **THEN** the backend permits that operation
