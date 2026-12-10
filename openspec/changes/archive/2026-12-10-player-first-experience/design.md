# Design

## Context

See the proposal for motivation and the playback-control delta for requirements. The React app currently renders access, connection, and playback cards together. Connection callback handling and household selection live in the connection panel; playback polls every 15 seconds and the API validates group membership against the configured household.

The existing Sonos playback response already includes position and duration, but drops `canSeek` and `itemId`. Group discovery returns player IDs but the client discards the accompanying player names. The API exposes only group volume and mute.

## Goals / Non-Goals

**Goals:**
- Keep the player-first presentation usable on phones and accessible with keyboard and assistive technology.
- Add room and seek operations without weakening controller authorization or the selected-household boundary.
- Reflect confirmed Sonos state and limit extra traffic.

**Non-Goals:**
- Changing Sonos grouping, selecting music sources, or adding a server-side preference store.
- Introducing Sonos event subscriptions or changing Entra roles.

## Decisions

### Player shell and connection lifecycle

Make the authorized controller's player the main screen. Use an accessible menu for sign-out and connection management and a separate room-volume panel. Keep connection status and callback processing active independently of whether the panel is open; an OAuth return requiring household selection, a connection error, or required administrator action must be surfaced automatically. Administrator-only, signed-out, denied, and access-check states remain reachable without playback privileges. Preserve visible error and stale-state messages.

Use responsive dark styling, clear focus indicators, suitable touch targets, and artwork fallback. Present previous, play or pause, next, and mute as round icon buttons with inline SVG icons and accessible names that describe the current action (for example `Pause` while playing); the primary play or pause button is larger. Avoid unmounting and remounting the playback panel merely to open menus so polling and selection state do not reset. Alternative: hiding the existing connection component until the menu opens is simpler but would delay OAuth callback processing and hide required action.

### Group selection

Store the last explicitly selected group ID in browser-local storage scoped to the signed-in account; never store tokens. Restore it only if the latest group list includes it. Otherwise choose a single available group, or request a selection if multiple groups exist. Apply the same rule after a selected group disappears, and never issue a playback command as part of selection. If storage is inaccessible, log the failure and continue with the single-group or explicit-choice behavior. Group IDs are ephemeral; no server migration or cross-device preference is needed.

### Seek and progress

Expose nullable `canSeek` and optional cloud-queue `itemId` from playback status, alongside existing position and duration. Display a local elapsed-time estimate only while playing, bounded by duration, and reconcile it on each successful poll, track or group change, visibility return, and command response. Freeze or mark it stale after failed refreshes; never invent missing position or duration.

Enable the accessible seek slider only when `canSeek` is explicitly true and position and duration are usable. Submit once on completion of a drag or keyboard interaction, not on every movement. Add a controller-authorized group seek endpoint that validates a nonnegative millisecond position and the Sonos integer range, validates group membership, and invokes Sonos `POST /groups/{groupId}/playback/seek`. Forward the observed `itemId` when available so Sonos can reject a seek on a changed track; when it is absent, recheck current playback before sending and acknowledge that a race cannot be eliminated. Validate against the latest known duration when available, since a seek beyond the end can skip tracks. Refresh playback after success and failure; report failures and mark the position stale if confirmation fails.

Sonos documents [seek](https://docs.sonos.com/reference/playback-seek-groupid.md) and [playback status](https://docs.sonos.com/reference/playback-playbackstatus.md), including `canSeek` and optional `itemId`. Alternative: always enabling seeking based on duration risks unsupported sources and incorrect track targeting.

### Room controls and membership

Treat each logical Sonos player as a room; a bonded stereo or home-theater setup is one logical player, not multiple physical devices. Preserve player names from the household's `getGroups` response and join them to the selected group's `playerIds`. Expose selected-group room state and per-room volume and mute operations under the existing controller authorization policy.

Before each room read or command, resolve the configured household's current groups and verify both the group and the player membership; reject a missing or foreign target. Membership may still change between validation and the upstream call, so handle Sonos errors by refreshing topology and reporting the outcome rather than claiming success. Validate volume as an integer from 0 to 100. Use Sonos player-volume get/set/mute endpoints, retain group endpoints for group actions, and never emulate group volume by issuing individual commands. Read each player's `fixed` state; disable only its volume adjustment when fixed and retain mute where supported.

Load room state when the panel opens, refresh it while visible at a bounded interval consistent with the existing polling/backoff strategy, and refresh both room and group state after a successful change. Do not overwrite an actively manipulated slider with a poll. Apply group and room volume when the slider is released, or when a keyboard adjustment finishes, with no separate apply button; never send a command per movement. If another release occurs while a command is in flight, send only the latest differing value afterwards and keep the slider focusable. Surface partial room read failures instead of inventing defaults; honor rate limits and stale-state behavior. The [Sonos volume guidance](https://docs.sonos.com/docs/volume.md) and [groups object](https://docs.sonos.com/reference/groups-objects.md) describe these semantics. Alternative: repeatedly polling every household player even when the panel is closed adds unnecessary Sonos requests.

## Risks / Trade-offs

- [Track or group changes during a command] -> Validate fresh state and include `itemId` when provided; report conflicts and refresh. Sonos does not provide an atomic group-membership precondition for player-volume requests.
- [Polling room state increases request volume] -> Poll only the selected group's rooms while its panel is visible; use bounded concurrency, backoff, and `Retry-After`.
- [Unknown source capability or unavailable metadata] -> Keep progress read-only or unavailable; never assume seeking is supported.
- [Group mute affects every room, including previously muted rooms] -> Keep group and room controls clearly distinguished and display refreshed Sonos state.
- [Storage or connection failure] -> Preserve explicit error and recovery paths, including callbacks when the menu is closed.

## Migration Plan

Deploy frontend and API together; keep existing group endpoints compatible. No data migration is needed. Roll back both components together if the new API contract or player flow causes problems; the stored preference is optional and can be ignored by the previous version.
