import { expect, test } from '@playwright/test'

test('room controls show confirmed state, fixed rooms, failures, and changed membership', async ({ page }) => {
  await page.clock.install()
  let volume = 30
  let muted = false
  let present = true
  let roomReads = 0
  let playbackReads = 0
  const operations: string[] = []
  await page.route('**/api/**', async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/access/controller') return route.fulfill({ status: 200 })
    if (path === '/api/access/administrator') return route.fulfill({ status: 403 })
    if (path === '/api/sonos/connection') return route.fulfill({ json: { status: 'connected', householdId: 'office' } })
    if (path === '/api/sonos/groups') return route.fulfill({ json: [{ id: 'group', name: 'Group', playerIds: ['one', 'two', 'three'] }] })
    if (path.endsWith('/playback')) {
      playbackReads++
      return route.fulfill({ json: {
        groupId: 'group', playbackState: 'PLAYBACK_STATE_PAUSED', positionMillis: null,
        currentItem: null, streamInfo: null, volume: 35, muted: false, volumeFixed: false,
      } })
    }
    if (path.endsWith('/rooms')) {
      roomReads++
      return route.fulfill({ json: [
        ...(present ? [{ id: 'one', name: 'Office', volume: { volume, muted, fixed: false }, error: null }] : []),
        { id: 'two', name: 'Fixed room', volume: { volume: 20, muted: false, fixed: true }, error: null },
        { id: 'three', name: 'Unavailable room', volume: null, error: 'Room volume could not be loaded.' },
      ] })
    }
    if (path.endsWith('/rooms/one/volume')) {
      operations.push('volume')
      volume = (route.request().postDataJSON() as { volume: number }).volume
      return route.fulfill({ status: 204 })
    }
    if (path.endsWith('/rooms/one/mute')) {
      operations.push('mute')
      if (!present) return route.fulfill({ status: 404, json: { title: 'The room left the group.' } })
      muted = true
      return route.fulfill({ status: 204 })
    }
    return route.fulfill({ status: 500 })
  })

  await page.goto('/')
  await expect(page.getByRole('button', { name: 'Room controls' })).toBeVisible()
  expect(roomReads).toBe(0)
  await page.getByRole('button', { name: 'Room controls' }).click()
  await expect(page.getByText('Room volume could not be loaded.')).toBeVisible()
  await expect(page.getByText('Volume is fixed for this room.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Mute Fixed room' })).toBeEnabled()
  const slider = page.getByLabel('Volume: 30')
  await slider.focus()
  await page.keyboard.press('ArrowRight')
  await page.keyboard.press('ArrowRight')
  expect(operations).toEqual([])
  await page.clock.fastForward(15_000)
  await expect.poll(() => roomReads).toBeGreaterThanOrEqual(2)
  await expect(page.getByLabel('Volume: 32')).toHaveValue('32')
  await page.getByRole('button', { name: 'Set Office volume' }).click()
  await expect(page.getByLabel('Volume: 32')).toBeEnabled()
  await page.getByRole('button', { name: 'Mute Office' }).click()
  await expect(page.getByRole('button', { name: 'Unmute Office' })).toBeVisible()
  expect(operations).toEqual(['volume', 'mute'])
  expect(roomReads).toBeGreaterThanOrEqual(3)
  expect(playbackReads).toBeGreaterThanOrEqual(3)
  present = false
  await page.getByRole('button', { name: 'Unmute Office' }).click()
  await expect(page.getByText('The room left the group.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Unmute Office' })).toHaveCount(0)
})
