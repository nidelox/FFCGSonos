import { expect, test, type Page } from '@playwright/test'

async function mockApi(page: Page, options: {
  controller?: boolean
  administrator?: boolean
  status?: string
  withPlayback?: boolean
} = {}) {
  await page.route('**/api/**', async (route) => {
    const url = new URL(route.request().url())
    if (url.pathname === '/api/access/controller') {
      return route.fulfill({ status: options.controller === false ? 403 : 200 })
    }
    if (url.pathname === '/api/access/administrator') {
      return route.fulfill({ status: options.administrator ? 200 : 403 })
    }
    if (url.pathname === '/api/sonos/connection') {
      return route.fulfill({ json: { status: options.status ?? 'connected', householdId: 'office' } })
    }
    if (url.pathname === '/api/sonos/groups') {
      return route.fulfill({ json: options.withPlayback
        ? [{ id: 'office', name: 'Office', playerIds: ['one'] }] : [] })
    }
    if (url.pathname === '/api/sonos/groups/office/playback' && options.withPlayback) {
      return route.fulfill({ json: {
        groupId: 'office', playbackState: 'PLAYBACK_STATE_PAUSED', positionMillis: 1000,
        canSeek: true, itemId: 'track', currentItem: { title: 'Test track', durationMillis: 120000 },
        streamInfo: null, volume: 35, muted: false, volumeFixed: false,
      } })
    }
    if (url.pathname === '/api/sonos/authorization/households') {
      return route.fulfill({ json: {
        status: 'selectionRequired',
        householdId: null,
        households: ['office', 'other'],
      } })
    }
    return route.fulfill({ status: 500, body: `Unexpected API path: ${url.pathname}` })
  })
}

test('controller sees player first and opens connection and sign-out from menu', async ({ page }) => {
  await mockApi(page)
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Playback controls' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Office Sonos connection' })).toBeHidden()
  await page.getByRole('button', { name: 'Menu' }).click()
  await page.getByRole('button', { name: 'Sonos connection' }).click()
  await expect(page.getByRole('heading', { name: 'Office Sonos connection' })).toBeVisible()
  await page.getByRole('button', { name: 'Menu' }).click()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect.poll(() => page.evaluate(() => sessionStorage.getItem('e2e-signout'))).toBe('true')
})

test('administrator without controller access can manage the connection', async ({ page }) => {
  await mockApi(page, { controller: false, administrator: true, status: 'notConnected' })
  await page.goto('/')
  await expect(page.getByRole('button', { name: 'Connect Sonos' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Playback controls' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Menu' }).click()
  await expect(page.getByLabel('Speaker group')).toHaveCount(0)
})

test('authorization callback exposes household selection without opening the menu', async ({ page }) => {
  await mockApi(page, { administrator: true })
  await page.goto('/?sonosAuthorization=complete')
  await expect(page.getByLabel('Office household')).toBeVisible()
  await expect(page.getByText('Choose the household used by the office before completing the connection.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Menu' })).toHaveAttribute('aria-expanded', 'false')
})

test('connection recovery is visible without opening the menu', async ({ page }) => {
  await mockApi(page, { status: 'reauthorizationRequired' })
  await page.goto('/')
  await expect(page.getByText('Ask an administrator to reconnect the office Sonos account.')).toBeVisible()
})

for (const viewport of [{ width: 375, height: 812 }, { width: 1440, height: 900 }]) {
  test(`player and recovery are usable with keyboard at ${viewport.width}px`, async ({ page }) => {
    await page.setViewportSize(viewport)
    await mockApi(page, { status: 'reauthorizationRequired', withPlayback: true })
    await page.goto('/')
    await expect(page.getByText('Test track')).toBeVisible()
    await expect(page.getByText('Ask an administrator to reconnect the office Sonos account.')).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
    const menu = page.getByRole('button', { name: 'Menu' })
    await expect(menu).toHaveText('')
    await expect(menu.locator('svg')).toHaveAttribute('aria-hidden', 'true')
    await menu.focus()
    await page.keyboard.press('Enter')
    await expect(menu).toHaveAttribute('aria-expanded', 'true')
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
    await page.keyboard.press('Tab')
    await expect(page.getByLabel('Speaker group')).toBeFocused()
    await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Refresh groups' })).toBeFocused()
    await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Sonos connection' })).toBeFocused()
    await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Sign out' })).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(menu).toHaveAttribute('aria-expanded', 'false')
    await expect(menu).toBeFocused()
    await page.getByLabel('Playback progress').focus()
    await expect(page.getByLabel('Playback progress')).toBeFocused()
  })
}
