import { expect, test } from '@playwright/test'

test('playback buttons are round icon buttons and group volume is set on release', async ({ page }) => {
  let volume = 35
  const volumes: number[] = []
  const commands: string[] = []
  await page.route('**/api/**', async (route) => {
    const request = route.request()
    const path = new URL(request.url()).pathname
    if (path === '/api/access/controller') return route.fulfill({ status: 200 })
    if (path === '/api/access/administrator') return route.fulfill({ status: 403 })
    if (path === '/api/sonos/connection') return route.fulfill({ json: { status: 'connected', householdId: 'office' } })
    if (path === '/api/sonos/groups') return route.fulfill({ json: [{ id: 'office', name: 'Office', playerIds: ['one'] }] })
    if (path.endsWith('/playback')) {
      return route.fulfill({ json: {
        groupId: 'office', playbackState: 'PLAYBACK_STATE_PAUSED', positionMillis: null,
        currentItem: { title: 'Track', durationMillis: null }, streamInfo: null,
        canSkip: true, canSkipBack: true, canPause: true, volume, muted: false, volumeFixed: false,
      } })
    }
    if (path.endsWith('/volume')) {
      volume = (request.postDataJSON() as { volume: number }).volume
      volumes.push(volume)
      return route.fulfill({ status: 204 })
    }
    if (path.includes('/commands/')) {
      commands.push(path.split('/').pop()!)
      return route.fulfill({ status: 204 })
    }
    return route.fulfill({ status: 500 })
  })

  await page.goto('/')
  for (const [name, size] of [['Previous', 52], ['Play', 76], ['Next', 52]] as const) {
    const button = page.getByRole('button', { name, exact: true })
    await expect(button.locator('svg')).toBeVisible()
    const box = await button.boundingBox()
    expect(box?.width).toBeCloseTo(size, 0)
    expect(box?.height).toBeCloseTo(size, 0)
    expect(await button.evaluate((element) => getComputedStyle(element).borderRadius)).toBe('50%')
  }
  await page.getByRole('button', { name: 'Play', exact: true }).click()
  await expect.poll(() => commands).toEqual(['play'])

  await expect(page.getByRole('button', { name: 'Set volume' })).toHaveCount(0)
  const slider = page.getByLabel(/^Group volume:/)
  const box = await slider.boundingBox()
  if (!box) throw new Error('Volume slider is not visible')
  const y = box.y + box.height / 2
  await page.mouse.move(box.x + box.width * 0.4, y)
  await page.mouse.down()
  await page.mouse.move(box.x + box.width * 0.8, y, { steps: 8 })
  expect(volumes).toEqual([])
  await page.mouse.up()
  await expect.poll(() => volumes.length).toBe(1)
  expect(volumes[0]).toBeGreaterThan(70)
  await expect(slider).toHaveValue(String(volumes[0]))
  await page.waitForTimeout(300)
  expect(volumes).toHaveLength(1)

  await slider.focus()
  await page.keyboard.press('ArrowLeft')
  await expect.poll(() => volumes).toEqual([volumes[0], volumes[0] - 1])
  await expect(slider).toBeFocused()
})
