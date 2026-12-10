# Spec Delta

## MODIFIED Requirements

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
