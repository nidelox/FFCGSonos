import { expect, test, type Page } from '@playwright/test'

type Playback = {
  groupId: string
  playbackState: string
  positionMillis: number | null
  canSeek: boolean | null
  itemId: string | null
  canSkip: boolean
  canSkipBack: boolean
  canPause: boolean
  currentItem: { title: string, durationMillis: number } | null
  streamInfo: null
  volume: number
  muted: boolean
  volumeFixed: boolean
}

function initialPlayback(): Playback {
  return {
    groupId: 'office', playbackState: 'PLAYBACK_STATE_PLAYING', positionMillis: 1000,
    canSeek: true, itemId: 'item-one', canSkip: true, canSkipBack: true, canPause: true,
    currentItem: { title: 'Track', durationMillis: 120000 }, streamInfo: null,
    volume: 30, muted: false, volumeFixed: false,
  }
}

async function setup(page: Page, state: { playback: Playback, failRead?: boolean, failSeek?: boolean }) {
  const seeks: { positionMillis: number, itemId: string | null }[] = []
  await page.route('**/api/**', async (route) => {
    const path = new URL(route.request().url()).pathname
    if (path === '/api/access/controller') return route.fulfill({ status: 200 })
    if (path === '/api/access/administrator') return route.fulfill({ status: 403 })
    if (path === '/api/sonos/connection') return route.fulfill({ json: { status: 'connected', householdId: 'office' } })
    if (path === '/api/sonos/groups') return route.fulfill({ json: [{ id: 'office', name: 'Office', playerIds: ['one'] }] })
    if (path.endsWith('/playback')) {
      return state.failRead ? route.fulfill({ status: 502, json: { title: 'Refresh failed' } })
        : route.fulfill({ json: state.playback })
    }
    if (path.endsWith('/seek')) {
      const request = route.request().postDataJSON() as { positionMillis: number, itemId: string | null }
      seeks.push(request)
      if (state.failSeek) return route.fulfill({ status: 409, json: { title: 'Track changed' } })
      state.playback = { ...state.playback, positionMillis: request.positionMillis }
      return route.fulfill({ status: 204 })
    }
    return route.fulfill({ status: 500 })
  })
  return seeks
}

test('progress advances, freezes on failed refresh, and reconciles paused playback', async ({ page }) => {
  await page.clock.install()
  const state = { playback: initialPlayback(), failRead: false }
  await setup(page, state)
  await page.goto('/')
  const progress = page.getByLabel('Playback progress')
  await expect(progress).toHaveAttribute('aria-valuetext', '0:01 of 2:00')
  await page.clock.fastForward(5_000)
  await expect(progress).toHaveAttribute('aria-valuetext', '0:06 of 2:00')
  state.failRead = true
  await page.clock.fastForward(10_000)
  await expect(page.getByText('Playback information may be out of date.')).toBeVisible()
  const frozen = await progress.getAttribute('aria-valuetext')
  await page.clock.fastForward(5_000)
  await expect(progress).toHaveAttribute('aria-valuetext', frozen!)
  state.failRead = false
  state.playback = { ...state.playback, playbackState: 'PLAYBACK_STATE_PAUSED', positionMillis: 8000 }
  await page.clock.fastForward(25_000)
  await expect(progress).toHaveAttribute('aria-valuetext', '0:08 of 2:00')
  await page.clock.fastForward(5_000)
  await expect(progress).toHaveAttribute('aria-valuetext', '0:08 of 2:00')
})

test('unsupported, unknown, and missing progress do not issue seeks', async ({ page }) => {
  const state = { playback: { ...initialPlayback(), canSeek: false } }
  const seeks = await setup(page, state)
  await page.goto('/')
  await expect(page.getByLabel('Playback progress')).toBeDisabled()
  state.playback.canSeek = null
  await page.reload()
  await expect(page.getByLabel('Playback progress')).toBeDisabled()
  state.playback.currentItem = null
  await page.reload()
  await expect(page.getByText('Playback progress is unavailable.')).toBeVisible()
  expect(seeks).toEqual([])
})

test('keyboard seek reports track changes and refreshes the confirmed position', async ({ page }) => {
  const state = { playback: initialPlayback(), failSeek: true }
  const seeks = await setup(page, state)
  await page.goto('/')
  const progress = page.getByLabel('Playback progress')
  await expect(progress).toBeEnabled()
  state.playback = { ...state.playback, itemId: 'item-two', positionMillis: 9000 }
  await progress.focus()
  await page.keyboard.press('ArrowRight')
  await expect(page.getByRole('alert')).toHaveText('Track changed')
  await expect(progress).toHaveAttribute('aria-valuetext', '0:09 of 2:00')
  expect(seeks).toHaveLength(1)
  expect(seeks[0].itemId).toBe('item-one')
})

test.describe('touch', () => {
  test.use({ hasTouch: true })

  test('submits one seek on touch and shows the confirmed position', async ({ page }) => {
    const state = { playback: { ...initialPlayback(), playbackState: 'PLAYBACK_STATE_PAUSED' } }
    const seeks = await setup(page, state)
    await page.goto('/')
    const progress = page.getByLabel('Playback progress')
    await expect(progress).toBeEnabled()
    await progress.scrollIntoViewIfNeeded()
    const box = await progress.boundingBox()
    if (!box) throw new Error('Seek slider is not visible')
    await page.touchscreen.tap(box.x + box.width / 2, box.y + box.height / 2)
    await expect(page.getByText('Playback position updated.')).toBeVisible()
    expect(seeks).toHaveLength(1)
    expect(seeks[0].positionMillis).toBeGreaterThan(0)
    await expect(progress).toHaveValue(String(seeks[0].positionMillis))
  })
})
