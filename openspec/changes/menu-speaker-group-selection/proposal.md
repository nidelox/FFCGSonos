# Proposal

## Why

The speaker-group selector and refresh button compete with the player for space even though changing groups is an occasional action. Moving them into the menu keeps the player focused while making the controlled group identifiable.

## What Changes

- Place speaker-group selection and refresh in the application menu, with the selected group name still visible on the player.
- Replace the menu's text button with an accessible menu icon.
- Make the action for choosing a group visible when a choice is required, and retain existing selection, recovery, and authorization behavior.
- Update relevant automated UI and Playwright coverage.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `sonos-playback-control`: Expose group selection through the menu while retaining a visible selected-group name and a clear path to an initial selection.

## Impact

- Player and application menu UI, accessibility, and group-selection state coordination.
- Frontend tests, Playwright tests, and directly related user documentation.
- No intended backend API or Sonos playback behavior changes.
