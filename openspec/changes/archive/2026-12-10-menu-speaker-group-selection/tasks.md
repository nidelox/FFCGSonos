# Tasks

## 1. Group selection and menu

- [x] 1.1 Share one authoritative group state between the application menu and player without changing selection behavior; verify account switching, restored and sole selections, group disappearance, refresh, and in-flight playback handling with frontend tests and the existing group-selection Playwright tests; commit the task.
- [x] 1.2 Move the group picker and refresh action into the menu for authorized controllers, retain the selected group name on the player, and provide a visible action to open selection when needed; update user documentation and verify selection, refresh, empty and error states, permissions, and persistence with frontend and Playwright tests; commit the task.
- [x] 1.3 Replace the menu text with an accessible menu icon while preserving expanded state, keyboard operation, Escape and focus restoration; verify icon accessibility, menu navigation, connection and sign-out actions, and mobile and desktop layouts with frontend and Playwright tests; commit the task.

## 2. Integration

- [x] 2.1 Run the relevant frontend tests, Playwright tests, lint, and production build; record results and commit the completed task.
  - Frontend tests: 29 passed. Playwright: 15 passed. Lint and production build passed, with two existing effect warnings and a bundle-size warning.
