# Proposal

## Why

The current interface presents access and connection details alongside the player, making everyday playback controls harder to find. A focused, mobile-first player would make office listening more intuitive while keeping administration accessible when needed.

## What Changes

- Replace the stacked status-card layout with a dark, immersive player centered on artwork, playback controls, speaker group selection, and group volume.
- Move sign-out and Sonos connection management into a menu while keeping access failures, connection problems, and authorization or household-selection steps visible when action is required.
- Restore the previously selected group when it remains available; otherwise select the sole available group or ask the user to choose if several exist.
- Show playback progress and duration when available. Investigate Sonos seek support and enable seeking when supported; otherwise present progress as read-only or unavailable. Report failed seeks and refresh the actual state.
- Add individual volume and mute controls for rooms in the selected group, accessible from the player, while retaining group-level controls.
- Preserve existing authorization boundaries, command failure reporting, and stale-state indications.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `sonos-playback-control`: Add group-selection restoration, progress display and conditional seeking, and individual room volume and mute controls within the selected group.

## Impact

- The React player, navigation, connection flow, and responsive styling will change.
- The backend will need to expose room information and individual volume and mute operations, and potentially a seek operation. Sonos API support and source-specific limitations for seeking and room controls need verification.
- Existing authentication, administrator-only connection management, and selected-household boundaries remain in force.
