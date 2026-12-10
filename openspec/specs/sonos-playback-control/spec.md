# sonos-playback-control Specification

## Purpose

Let authorized employees view and control existing Sonos playback in the selected office household.

## Requirements

### Requirement: Select an existing group
The application SHALL list the existing groups in the configured office household and allow an authorized employee to select one for control.

#### Scenario: Select a group
- **WHEN** an employee selects an available group
- **THEN** the application shows controls and state for that group

#### Scenario: Group changes externally
- **WHEN** the selected group no longer exists because the Sonos grouping changed
- **THEN** the application refreshes the group list and asks the employee to select an available group

### Requirement: Show playback state
The application SHALL show the selected group's current playback state and available now-playing metadata.

#### Scenario: Metadata is available
- **WHEN** the selected group is playing and Sonos provides track metadata
- **THEN** the application displays the playback state and available track information

#### Scenario: Metadata is unavailable
- **WHEN** Sonos does not provide track metadata
- **THEN** the application indicates that the information is unavailable rather than showing stale information as current

### Requirement: Control existing playback
The application SHALL allow authorized employees to play, pause, skip forward, and skip backward on the selected group when the current source supports the command.

#### Scenario: Pause playback
- **WHEN** an employee pauses an actively playing selected group
- **THEN** the application sends the pause command to that group and reflects the resulting state

#### Scenario: Unsupported or failed command
- **WHEN** the current source rejects a skip or another playback command fails
- **THEN** the application reports the failure and does not present it as successful

### Requirement: Control volume
The application SHALL allow authorized employees to adjust the selected group's volume and mute state.

#### Scenario: Set group volume
- **WHEN** an employee submits a valid volume for the selected group
- **THEN** the application applies it to that group and displays the resulting volume

#### Scenario: Change mute state
- **WHEN** an employee mutes or unmutes the selected group
- **THEN** the application applies the requested mute state and displays the result

#### Scenario: Invalid volume
- **WHEN** a request contains a volume outside the Sonos-supported range
- **THEN** the backend rejects it without sending a volume command

### Requirement: Reflect external changes
The application SHALL refresh group and playback state while the controller is open so that changes made elsewhere become visible.

#### Scenario: Playback changes in Sonos
- **WHEN** another Sonos controller changes the playback state
- **THEN** the application displays the updated state after its next successful refresh

#### Scenario: Sonos is unavailable
- **WHEN** the application cannot obtain current state from Sonos
- **THEN** it indicates that the displayed state may be stale and reports the connection problem
