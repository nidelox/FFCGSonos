# Design

## Context

See the proposal for motivation and the playback delta for observable behavior. The application header owns the menu, while the playback panel owns group discovery, selection, and preference persistence. The current menu supports keyboard opening and Escape-to-close focus restoration.

## Goals / Non-Goals

**Goals:**
- Coordinate the menu and player without maintaining competing group selections.
- Preserve existing group reconciliation, playback safety, and accessibility across desktop and mobile layouts.

**Non-Goals:**
- Changing Sonos grouping, backend APIs, playback commands, or connection-management permissions.

## Decisions

### One owner for group state

Move or share group state and actions at an appropriate common owner so the menu picker and player use one authoritative selection. Keep the existing account-scoped preference, refresh, request cancellation, stale-state handling, and in-flight command safeguards. Do not fetch an independent second list for the menu: it could disagree with the player.

### Menu and player responsibilities

Put the group picker and refresh action inside the existing menu for authorized controllers; retain connection and sign-out actions for their existing roles. Display the selected group name unobtrusively in the player. When a selection is required, provide a visible action that opens the menu and makes the picker reachable. Preserve loading, empty, and error feedback without hiding a required action behind an undiscoverable menu.

### Accessible icon and interaction

Replace the text toggle with a three-line menu icon and keep the accessible name `Menu`, expanded state, and menu relationship. Preserve keyboard access, Escape-to-close, and focus restoration; ensure the group controls remain usable with keyboard and touch. Keep the existing menu instead of adding a separate group dialog to avoid another navigation surface.

## Risks / Trade-offs

- Group state moving across components can invalidate in-flight playback requests or leak a prior account's selection -> preserve existing request-version checks, account isolation, and regression tests.
- Hiding selection can make the player appear stuck when a group disappears -> keep status feedback and a direct action to open the picker.
- A denser menu can affect small screens or focus order -> verify mobile and desktop layouts and keyboard navigation with Playwright.

## Migration Plan

Deploy with the frontend; existing saved group preferences and backend APIs remain unchanged. Roll back the frontend if necessary; no data migration is needed.
