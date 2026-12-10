import { expect, test, type Page } from '@playwright/test'

const office = { id: 'office', name: 'Office', playbackState: null, playerIds: ['one'] }
const meeting = { id: 'meeting', name: 'Meeting', playbackState: null, playerIds: ['two'] }

async function setup(page: Page, getGroups: () => typeof office[] | null) {
  const commands: string[] = []
  await page.route('**/api/**', async (route) => {
    const path = new URL(route.request().url()).pathname
    if (route.request().method() !== 'GET') commands.push(path)
    if (path === '/api/access/controller') return route.fulfill({ status: 200 })
    if (path === '/api/access/administrator') return route.fulfill({ status: 403 })
    if (path === '/api/sonos/connection') return route.fulfill({ json: { status: 'connected', householdId: 'office' } })
    if (path === '/api/sonos/groups') {
      const groups = getGroups()
      return groups ? route.fulfill({ json: groups }) : route.fulfill({ status: 503 })
    }
    if (path.endsWith('/playback')) return route.fulfill({ json: {
      groupId: path.split('/')[4], playbackState: 'PLAYBACK_STATE_PAUSED', positionMillis: null,
      canSkip: null, canSkipBack: null, canPause: null, currentItem: null, streamInfo: null,
      volume: 25, muted: false, volumeFixed: false,
    } })
    return route.fulfill({ status: 500 })
  })

  return commands
}

test('a group loading error remains visible and the menu can retry', async ({ page }) => {
  let groups: typeof office[] | null = null
  await setup(page, () => groups)
  await page.goto('/')
  await expect(page.getByRole('alert')).toBeVisible()
  await page.getByRole('button', { name: 'Menu' }).click()
  groups = [office]
  await page.getByRole('button', { name: 'Refresh groups' }).click()
  await expect(page.getByLabel('Speaker group')).toHaveValue('office')
  await expect(page.getByRole('alert')).toHaveCount(0)
  await page.getByRole('button', { name: 'Menu' }).click()
  await expect(page.getByText('Speaker group: Office')).toBeVisible()
})

test('selection is account-scoped and adapts to changed groups without playback commands', async ({ page }) => {
  let groups = [office, meeting]
  const commands = await setup(page, () => groups)
  await page.goto('/')
  const selector = page.getByLabel('Speaker group')
  await expect(page.getByText('Choose a speaker group to view its playback.')).toBeVisible()
  await page.getByRole('button', { name: 'Choose speaker group' }).click()
  await expect(selector).toBeFocused()
  await selector.selectOption('meeting')
  await page.getByRole('button', { name: 'Menu' }).click()
  await expect(page.getByText('Speaker group: Meeting')).toBeVisible()
  await expect(selector).toBeHidden()
  await page.reload()
  await page.getByRole('button', { name: 'Menu' }).click()
  await expect(selector).toHaveValue('meeting')
  await page.evaluate(() => sessionStorage.setItem('e2e-account', 'another-account'))
  await page.reload()
  await page.getByRole('button', { name: 'Menu' }).click()
  await expect(selector).toHaveValue('')
  await expect(page.getByText('Choose a speaker group to view its playback.')).toBeVisible()
  groups = [office]
  await page.getByRole('button', { name: 'Refresh groups' }).click()
  await expect(selector).toHaveValue('office')
  groups = []
  await page.getByRole('button', { name: 'Refresh groups' }).click()
  await expect(page.getByText('No existing Sonos groups are available.')).toBeVisible()
  expect(commands).toEqual([])
})

test('storage failures leave explicit selection usable', async ({ page }) => {
  await page.addInitScript(() => {
    const getItem = Storage.prototype.getItem
    const setItem = Storage.prototype.setItem
    Storage.prototype.getItem = function (key) {
      if (this === localStorage) throw new Error('Storage blocked')
      return getItem.call(this, key)
    }
    Storage.prototype.setItem = function (key, value) {
      if (this === localStorage) throw new Error('Storage blocked')
      return setItem.call(this, key, value)
    }
  })
  const commands = await setup(page, () => [office, meeting])
  await page.goto('/')
  await expect(page.getByText('Choose a speaker group to view its playback.')).toBeVisible()
  await page.getByRole('button', { name: 'Menu' }).click()
  await page.getByLabel('Speaker group').selectOption('office')
  await expect(page.getByText('No track information is available.')).toBeVisible()
  expect(commands).toEqual([])
})
