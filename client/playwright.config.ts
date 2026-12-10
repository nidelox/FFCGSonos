import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: './e2e',
  use: {
    baseURL: 'http://127.0.0.1:4178',
    ...devices['Desktop Chrome'],
  },
  webServer: {
    command: 'npm run dev:e2e',
    url: 'http://127.0.0.1:4178',
    reuseExistingServer: false,
  },
})
