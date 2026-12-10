# sonos-connection Specification

## Purpose

Provide a secure, administrator-managed shared connection to the Sonos account for the office system.

## Requirements

### Requirement: Authorize the shared Sonos account
The system SHALL allow a designated administrator to authorize a shared Sonos account and select the office household when more than one household is available.

#### Scenario: Connect an account with one household
- **WHEN** an administrator successfully authorizes a Sonos account with one household
- **THEN** the system associates that household with the office controller

#### Scenario: Connect an account with multiple households
- **WHEN** an administrator successfully authorizes a Sonos account with multiple households
- **THEN** the system asks the administrator to select the office household before enabling controls

#### Scenario: Authorization fails or is cancelled
- **WHEN** authorization is denied, cancelled, or fails validation
- **THEN** the system reports that the connection was not completed and does not replace an existing working connection

### Requirement: Protect Sonos credentials
The system SHALL keep the Sonos client secret and authorization tokens out of the browser and persist the shared authorization securely.

#### Scenario: Browser uses controls
- **WHEN** an employee uses the controller
- **THEN** the application does not send Sonos secrets or tokens to the browser

#### Scenario: Backend restarts
- **WHEN** the backend restarts after a successful connection
- **THEN** it can recover the shared authorization without asking an employee to reconnect

### Requirement: Renew and recover authorization
The system SHALL refresh expired Sonos access tokens and report when administrator reauthorization is required.

#### Scenario: Access token expires
- **WHEN** the Sonos access token expires and the refresh token remains valid
- **THEN** the backend obtains a replacement token and continues the requested operation

#### Scenario: Authorization can no longer be refreshed
- **WHEN** the Sonos authorization is revoked or refresh fails permanently
- **THEN** the application shows that reconnection is required and an administrator can reconnect the account

### Requirement: Connection status
The system SHALL communicate whether the office Sonos connection is usable, needs setup or reconnection, or is temporarily unavailable.

#### Scenario: Office system has not been connected
- **WHEN** an authorized employee opens the controller before setup is complete
- **THEN** the application indicates that an administrator must connect the office Sonos system
