# Tasks

## 1. Sonos API extensions

- [x] 1.1 Preserve named logical players from household group discovery and expose selected-group room state; verify client and controller tests cover bonded players, group membership, missing data, partial failures, and foreign targets; commit.
- [x] 1.2 Add controller-authorized room volume and mute operations with current group membership validation and fixed-volume handling; verify API tests cover valid and invalid values, role restrictions, out-of-group players, changed membership, and Sonos failures; commit.
- [x] 1.3 Expose `canSeek` and optional `itemId` and add a validated group seek operation; verify client and API tests cover request payloads, group and role restrictions, invalid positions, track changes, and unsupported or failed commands; commit.

## 2. Player-first experience

- [x] 2.1 Replace the stacked authorized view with a responsive dark player shell and accessible menu; set up Playwright with deterministic authentication and API fixtures, and verify frontend and Playwright tests cover sign-out, connection access, controller and administrator-only roles, and OAuth callback, household selection, and recovery states when the menu is closed; commit.
- [x] 2.2 Restore the signed-in user's selected group and handle sole, multiple, vanished, and absent groups; verify frontend and Playwright tests cover storage failures, account changes, and no playback command on selection; commit.
- [x] 2.3 Display locally advancing playback progress with accessible conditional seeking and confirmed-state refresh; verify frontend and Playwright tests cover playing, paused, missing metadata, unsupported or unknown seeking, track changes, failed seeks, stale state, and keyboard and touch interactions; commit.
- [x] 2.4 Add the selected-group room-volume panel while retaining group volume and mute; verify frontend and Playwright tests cover fixed volume, mute, state refresh, membership changes, partial failures, and slider interactions without command flooding; commit.
- [x] 2.5 Update the user-facing connection and playback documentation for the menu, group selection, progress, and room controls; verify the documented flows match the completed interface; commit.
- [x] 2.6 Polish the player with round icon playback and mute buttons and apply group and room volume when a slider is released instead of using a button; verify frontend and Playwright tests cover accessible button names, round icon rendering, a single request per drag, keyboard changes, and focus retention; update the documentation; commit.

## 3. Integration

- [x] 3.1 Run the affected API tests, frontend and Playwright tests, lint, and production build; verify the player and connection recovery flows at mobile and desktop sizes, including keyboard navigation, and document any unavailable live-Sonos verification; commit.

  Integration verification used deterministic API and authentication fixtures. Live Sonos verification was not performed; it requires the office Sonos connection and authorized test accounts described in the README.
