# sonos-playback-control Specification

## Purpose

Let authorized employees view and control existing Sonos playback in the selected office household.

## Requirements

### Requirement: Select an existing group
The application SHALL list the existing groups in the configured office household and allow an authorized employee to select one for control through the application menu. It SHALL restore a previously selected group when available, otherwise select the sole available group or require a choice among multiple groups.

#### Scenario: Select a group
- **WHEN** an employee selects an available group
- **THEN** the application shows controls and state for that group

#### Scenario: Restore a previous selection
- **WHEN** the employee opens the controller and their previously selected group is available
- **THEN** the application selects that group without starting or changing playback

#### Scenario: Only one group is available
- **WHEN** no previous selection is available and exactly one group exists
- **THEN** the application selects that group without starting or changing playback

#### Scenario: Multiple groups are available
- **WHEN** no previous selection is available and multiple groups exist
- **THEN** the application asks the employee to choose a group

#### Scenario: Group changes externally
- **WHEN** the selected group no longer exists because the Sonos grouping changed
- **THEN** the application refreshes the group list, clears the unavailable selection, and selects the sole remaining group or asks the employee to choose among multiple remaining groups

#### Scenario: No group is available
- **WHEN** no groups are available
- **THEN** the application reports that no groups are available and does not display stale group controls as current

#### Scenario: Open group selection
- **WHEN** an authorized controller opens the application menu
- **THEN** the controller can select or refresh the available speaker groups there

#### Scenario: Selection is required
- **WHEN** multiple groups are available and none is selected
- **THEN** the player visibly offers an action that opens group selection in the menu

#### Scenario: Selected group is visible
- **WHEN** a group is selected and the menu is closed
- **THEN** the player displays the selected group's name

### Requirement: Player-first navigation
The application SHALL present playback as the primary view for authorized controllers and provide menu access to Sonos connection information and sign-out.

#### Scenario: Controller opens the application
- **WHEN** an authorized controller opens the application
- **THEN** the player is the primary view without separate access-granted or connection cards competing with it

#### Scenario: User opens the menu
- **WHEN** a signed-in user opens the menu
- **THEN** the user can access Sonos connection information and sign out, subject to their existing permissions

#### Scenario: Connection requires attention
- **WHEN** Sonos needs setup, reconnection, or household selection, or authorization returns an error
- **THEN** the application makes the required status or action visible without requiring the user to discover it in a closed menu

#### Scenario: Administrator without playback access
- **WHEN** an administrator without the controller role signs in
- **THEN** the application provides connection management without exposing playback controls

#### Scenario: Playback controls are identifiable
- **WHEN** the player is shown for the selected group
- **THEN** previous, play or pause, next, and mute are presented as round icon buttons whose accessible names describe their current action

#### Scenario: Menu button is identifiable
- **WHEN** the application menu is available
- **THEN** its button displays a menu icon instead of text and has an accessible name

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
The application SHALL allow authorized employees to adjust the selected group's volume and mute state. A volume adjustment SHALL be applied when the employee finishes adjusting the control, not on every movement.

#### Scenario: Set group volume
- **WHEN** an employee adjusts the group volume control and releases it, or finishes a keyboard adjustment, with a valid volume
- **THEN** the application applies that volume to the group once and displays the resulting volume

#### Scenario: Volume control is moved but not released
- **WHEN** an employee is still dragging the group volume control
- **THEN** the application sends no volume command and a background refresh does not overwrite the position being chosen

#### Scenario: Change mute state
- **WHEN** an employee mutes or unmutes the selected group
- **THEN** the application applies the requested mute state and displays the result

#### Scenario: Invalid volume
- **WHEN** a request contains a volume outside the Sonos-supported range
- **THEN** the backend rejects it without sending a volume command

### Requirement: Show playback progress
The application SHALL show the selected group's elapsed playback position and track duration when available, and SHALL indicate when progress information is unavailable or stale.

#### Scenario: Timed playback
- **WHEN** current position and duration are available for the selected group
- **THEN** the player displays progress and elapsed and total time, updating as playback proceeds and reconciling with refreshed Sonos state

#### Scenario: Position or duration is unavailable
- **WHEN** the current source does not provide usable progress information
- **THEN** the player indicates that the unavailable information cannot be displayed instead of inventing a position or duration

#### Scenario: Playback state is stale
- **WHEN** the application cannot refresh playback state
- **THEN** it indicates that the displayed progress may be stale rather than presenting it as confirmed current state

### Requirement: Seek within playback
The application SHALL allow an authorized employee to seek within the current track when Sonos reports that seeking is supported and a usable position and duration are available.

#### Scenario: Seek to a position
- **WHEN** an employee chooses a valid position in a seekable track
- **THEN** the application requests the position for the selected group and displays the position confirmed by a subsequent playback refresh

#### Scenario: Seeking is unsupported or unknown
- **WHEN** Sonos reports seeking is unsupported or does not report whether seeking is available
- **THEN** the progress indicator is read-only and no seek command is sent

#### Scenario: Track changes during a seek
- **WHEN** Sonos can identify the current track and it changes before the seek is processed
- **THEN** the application does not apply the seek to the new track and reports the failure

#### Scenario: Seek fails
- **WHEN** Sonos rejects a seek or the command cannot be confirmed
- **THEN** the application reports the failure and refreshes playback state or indicates that it may be stale

### Requirement: Control room volume
The application SHALL let authorized controllers view and adjust the volume and mute state of each room in the selected group without removing group-level volume and mute controls.

#### Scenario: View rooms in the selected group
- **WHEN** a controller opens room controls
- **THEN** the application shows the names and current volume and mute states of rooms in the selected group, not rooms belonging only to other groups

#### Scenario: Adjust a room
- **WHEN** a controller changes a room's volume by releasing its slider, or changes its mute state
- **THEN** the application targets that room and shows the state confirmed by Sonos, including any resulting group-volume change

#### Scenario: Room slider is moved but not released
- **WHEN** a controller is still dragging a room's volume slider
- **THEN** the application sends no room command and a refresh does not overwrite the position being chosen

#### Scenario: Fixed room volume
- **WHEN** a room reports a fixed volume
- **THEN** the application indicates that its volume cannot be adjusted while retaining mute control when supported

#### Scenario: Invalid room volume or unauthorized target
- **WHEN** a request contains an invalid volume or targets a room outside the selected group in the configured household
- **THEN** the backend rejects the request without sending the room command

#### Scenario: Room membership or state changes
- **WHEN** a room leaves the selected group or its state changes externally
- **THEN** the application refreshes the room list and state and does not present unavailable or stale controls as current

#### Scenario: Room control fails
- **WHEN** a room's state cannot be loaded or a command fails
- **THEN** the application reports the problem and does not present an unconfirmed change as successful

### Requirement: Reflect external changes
The application SHALL refresh group and playback state while the controller is open so that changes made elsewhere become visible.

#### Scenario: Playback changes in Sonos
- **WHEN** another Sonos controller changes the playback state
- **THEN** the application displays the updated state after its next successful refresh

#### Scenario: Sonos is unavailable
- **WHEN** the application cannot obtain current state from Sonos
- **THEN** it indicates that the displayed state may be stale and reports the connection problem
