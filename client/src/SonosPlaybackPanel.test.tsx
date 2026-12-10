import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import SonosPlaybackPanel from './SonosPlaybackPanel'

const jsonResponse = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })

const groups = [
  { id: 'group-one', name: 'Office', playbackState: 'PLAYBACK_STATE_PLAYING', playerIds: ['player-one'] },
]

const playback = {
  groupId: 'group-one',
  playbackState: 'PLAYBACK_STATE_PLAYING',
  positionMillis: 1000,
  canSkip: true,
  canSkipBack: true,
  canPause: true,
  currentItem: {
    title: 'Test track',
    artist: 'Test artist',
    album: 'Test album',
    imageUrl: null,
    serviceName: 'Test service',
    durationMillis: 120000,
  },
  streamInfo: null,
  volume: 35,
  muted: false,
  volumeFixed: false,
}

describe('SonosPlaybackPanel', () => {
  const getApiAccessToken = vi.fn()

  beforeEach(() => {
    vi.clearAllMocks()
    localStorage.clear()
    getApiAccessToken.mockResolvedValue('test-access-token')
    vi.stubGlobal('fetch', vi.fn())
  })

  afterEach(() => {
    vi.useRealTimers()
    vi.restoreAllMocks()
  })

  it('restores an account preference and chooses again when the group disappears', async () => {
    const second = { id: 'group-two', name: 'Meeting room', playbackState: null, playerIds: ['player-two'] }
    let availableGroups = [...groups, second]
    localStorage.setItem('sonos.selectedGroup.employee', 'group-two')
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(availableGroups)
      if (String(input).endsWith('/playback')) return jsonResponse(playback)
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)

    await waitFor(() => expect(screen.getByLabelText('Speaker group')).toHaveValue('group-two'))
    availableGroups = groups
    fireEvent.click(screen.getByRole('button', { name: 'Refresh groups' }))
    await waitFor(() => expect(screen.getByLabelText('Speaker group')).toHaveValue('group-one'))
    availableGroups = []
    fireEvent.click(screen.getByRole('button', { name: 'Refresh groups' }))
    expect(await screen.findByText('No existing Sonos groups are available.')).toBeVisible()
    expect(screen.queryByText('Test track')).not.toBeInTheDocument()
    expect(vi.mocked(fetch).mock.calls.every(([, init]) => !init?.method || init.method === 'GET')).toBe(true)
  })

  it('asks for a choice when the selected group vanishes and several remain', async () => {
    const extra = (id: string, name: string) => ({ id, name, playbackState: null, playerIds: [] })
    let available = [...groups, extra('group-two', 'Meeting room'), extra('group-three', 'Kitchen')]
    localStorage.setItem('sonos.selectedGroup.employee', 'group-one')
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(available)
      if (String(input).endsWith('/playback')) return jsonResponse(playback)
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    await waitFor(() => expect(screen.getByLabelText('Speaker group')).toHaveValue('group-one'))
    expect(await screen.findByText('Test track')).toBeVisible()

    available = available.slice(1)
    fireEvent.click(screen.getByRole('button', { name: 'Refresh groups' }))

    await waitFor(() => expect(screen.getByLabelText('Speaker group')).toHaveValue(''))
    expect(screen.getByText('Choose a speaker group to view its playback.')).toBeVisible()
    expect(screen.queryByText('Test track')).not.toBeInTheDocument()
    expect(vi.mocked(fetch).mock.calls.every(([, init]) => !init?.method || init.method === 'GET')).toBe(true)
  })

  it('keeps menu selection authoritative when an earlier playback request finishes late', async () => {
    const target = document.createElement('div')
    document.body.appendChild(target)
    const second = { id: 'group-two', name: 'Meeting room', playbackState: null, playerIds: [] }
    let finishFirst!: (response: Response) => void
    const firstPlayback = new Promise<Response>((resolve) => { finishFirst = resolve })
    localStorage.setItem('sonos.selectedGroup.employee', 'group-one')
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse([...groups, second])
      if (String(input) === '/api/sonos/groups/group-one/playback') return firstPlayback
      if (String(input) === '/api/sonos/groups/group-two/playback') {
        return jsonResponse({ ...playback, groupId: 'group-two', currentItem: { ...playback.currentItem, title: 'Meeting track' } })
      }
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    const { unmount } = render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken}
      groupPickerTarget={target} />)
    await waitFor(() => expect(target.querySelector('select')).toHaveValue('group-one'))
    await waitFor(() => expect(fetch).toHaveBeenCalledWith(
      '/api/sonos/groups/group-one/playback', expect.anything(),
    ))
    fireEvent.change(screen.getByLabelText('Speaker group'), { target: { value: 'group-two' } })
    expect(await screen.findByText('Meeting track')).toBeVisible()
    await act(async () => { finishFirst(jsonResponse(playback)) })
    expect(screen.queryByText('Test track')).not.toBeInTheDocument()
    expect(screen.getByText('Meeting track')).toBeVisible()
    unmount()
    target.remove()
  })

  it('asks for a choice when storage is unavailable and multiple groups exist', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('blocked') })
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('blocked') })
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse([
        ...groups,
        { id: 'group-two', name: 'Meeting room', playbackState: null, playerIds: [] },
      ])
      if (String(input).endsWith('/playback')) return jsonResponse(playback)
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    expect(await screen.findByText('Choose a speaker group to view its playback.')).toBeVisible()
    fireEvent.change(screen.getByLabelText('Speaker group'), { target: { value: 'group-one' } })
    expect(await screen.findByText('Test track')).toBeVisible()
    expect(console.error).toHaveBeenCalledTimes(2)
  })

  it('loads the selected group playback and displays available metadata', async () => {
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(groups)
      if (String(input) === '/api/sonos/groups/group-one/playback') return jsonResponse(playback)
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)

    fireEvent.change(await screen.findByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })

    expect(await screen.findByText('Test track')).toBeInTheDocument()
    expect(screen.getByText('Test artist')).toBeInTheDocument()
    expect(screen.getByText('Test album')).toBeInTheDocument()
    expect(screen.getByText('Playback state: PLAYBACK_STATE_PLAYING')).toBeInTheDocument()
    expect(screen.getByLabelText('Group volume: 35')).toHaveValue('35')
    const playbackRequest = vi.mocked(fetch).mock.calls.find(([input]) =>
      String(input) === '/api/sonos/groups/group-one/playback')
    expect(playbackRequest?.[1]?.credentials).toBe('same-origin')
    expect(new Headers(playbackRequest?.[1]?.headers).get('Authorization'))
      .toBe('Bearer test-access-token')
  })

  it('explains when Sonos does not provide track metadata', async () => {
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(groups)
      if (String(input) === '/api/sonos/groups/group-one/playback') {
        return jsonResponse({ ...playback, currentItem: null })
      }
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    fireEvent.change(await screen.findByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })

    expect(await screen.findByText('No track information is available.')).toBeInTheDocument()
  })

  it('reports command errors without presenting the command as successful', async () => {
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path === '/api/sonos/groups/group-one/playback') return jsonResponse(playback)
      if (path === '/api/sonos/groups/group-one/commands/pause' && init?.method === 'POST') {
        return jsonResponse({ title: 'Sonos rejected the request for the current playback source.' }, 409)
      }
      throw new Error(`Unexpected request: ${path}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    fireEvent.change(await screen.findByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })
    fireEvent.click(await screen.findByRole('button', { name: 'Pause' }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Sonos rejected the request for the current playback source.',
    )
    expect(screen.queryByText('Playback updated.')).not.toBeInTheDocument()
  })

  it('refreshes playback state after a successful command', async () => {
    let playbackState = 'PLAYBACK_STATE_PLAYING'
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path === '/api/sonos/groups/group-one/playback') {
        return jsonResponse({ ...playback, playbackState })
      }
      if (path === '/api/sonos/groups/group-one/commands/pause' && init?.method === 'POST') {
        playbackState = 'PLAYBACK_STATE_PAUSED'
        return new Response(null, { status: 204 })
      }
      throw new Error(`Unexpected request: ${path}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    fireEvent.change(await screen.findByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })
    fireEvent.click(await screen.findByRole('button', { name: 'Pause' }))

    expect(await screen.findByText('Playback state: PLAYBACK_STATE_PAUSED')).toBeInTheDocument()
    await waitFor(() => expect(screen.getByText('Playback updated.')).toBeInTheDocument())
    expect(fetch).toHaveBeenCalledTimes(4)
  })

  it('applies volume and mute changes, then displays the refreshed values', async () => {
    let currentVolume = 35
    let muted = false
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path === '/api/sonos/groups/group-one/playback') {
        return jsonResponse({ ...playback, volume: currentVolume, muted })
      }
      if (path === '/api/sonos/groups/group-one/volume' && init?.method === 'PUT') {
        currentVolume = (JSON.parse(String(init.body)) as { volume: number }).volume
        return new Response(null, { status: 204 })
      }
      if (path === '/api/sonos/groups/group-one/mute' && init?.method === 'PUT') {
        muted = (JSON.parse(String(init.body)) as { muted: boolean }).muted
        return new Response(null, { status: 204 })
      }
      throw new Error(`Unexpected request: ${path}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    fireEvent.change(await screen.findByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })
    const groupSlider = await screen.findByLabelText('Group volume: 35')
    fireEvent.change(groupSlider, { target: { value: '50' } })
    fireEvent.change(groupSlider, { target: { value: '64' } })
    expect(vi.mocked(fetch).mock.calls.some(([input]) => String(input).endsWith('/volume'))).toBe(false)
    expect(screen.queryByRole('button', { name: 'Set volume' })).not.toBeInTheDocument()
    fireEvent.pointerUp(groupSlider)
    fireEvent.click(groupSlider)

    expect(await screen.findByLabelText('Group volume: 64')).toHaveValue('64')
    fireEvent.click(screen.getByRole('button', { name: 'Mute' }))

    expect(await screen.findByRole('button', { name: 'Unmute' })).toBeInTheDocument()
    const volumeRequests = vi.mocked(fetch).mock.calls.filter(([input]) =>
      String(input) === '/api/sonos/groups/group-one/volume')
    const muteRequest = vi.mocked(fetch).mock.calls.find(([input]) =>
      String(input) === '/api/sonos/groups/group-one/mute')
    expect(volumeRequests).toHaveLength(1)
    expect(JSON.parse(String(volumeRequests[0][1]?.body))).toEqual({ volume: 64 })
    expect(JSON.parse(String(muteRequest?.[1]?.body))).toEqual({ muted: true })
  })

  it('updates playback when another controller changes it', async () => {
    vi.useFakeTimers()
    let playbackState = 'PLAYBACK_STATE_PLAYING'
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(groups)
      if (String(input) === '/api/sonos/groups/group-one/playback') {
        return jsonResponse({ ...playback, playbackState })
      }
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    await act(async () => {
      await Promise.resolve()
      await Promise.resolve()
      await Promise.resolve()
    })
    fireEvent.change(screen.getByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })
    await act(async () => {
      await Promise.resolve()
      await Promise.resolve()
      await Promise.resolve()
    })
    expect(screen.getByText('Playback state: PLAYBACK_STATE_PLAYING')).toBeInTheDocument()

    playbackState = 'PLAYBACK_STATE_PAUSED'
    await act(async () => {
      await vi.advanceTimersByTimeAsync(15_000)
    })

    expect(screen.getByText('Playback state: PLAYBACK_STATE_PAUSED')).toBeInTheDocument()
  })

  it('backs off after failed refreshes and marks the last playback stale', async () => {
    vi.useFakeTimers()
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    let playbackRequests = 0
    let playbackState = 'PLAYBACK_STATE_PLAYING'
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(groups)
      if (String(input) === '/api/sonos/groups/group-one/playback') {
        playbackRequests++
        if (playbackRequests === 2) {
          return jsonResponse({ title: 'Sonos is temporarily unavailable.', stateMayBeStale: true }, 502)
        }

        return jsonResponse({ ...playback, playbackState })
      }
      throw new Error(`Unexpected request: ${String(input)}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    await act(async () => {
      await Promise.resolve()
      await Promise.resolve()
      await Promise.resolve()
    })
    fireEvent.change(screen.getByLabelText('Speaker group'), {
      target: { value: 'group-one' },
    })
    await act(async () => {
      await Promise.resolve()
      await Promise.resolve()
      await Promise.resolve()
    })

    await act(async () => {
      await vi.advanceTimersByTimeAsync(15_000)
    })
    expect(screen.getByText('Playback information may be out of date.')).toBeInTheDocument()
    expect(screen.getByText('Test track')).toBeInTheDocument()
    expect(playbackRequests).toBe(2)

    playbackState = 'PLAYBACK_STATE_PAUSED'
    await act(async () => {
      await vi.advanceTimersByTimeAsync(29_999)
    })
    expect(playbackRequests).toBe(2)
    await act(async () => {
      await vi.advanceTimersByTimeAsync(1)
    })

    expect(playbackRequests).toBe(3)
    expect(screen.getByText('Playback state: PLAYBACK_STATE_PAUSED')).toBeInTheDocument()
    expect(screen.queryByText('Playback information may be out of date.')).not.toBeInTheDocument()
  })

  it('advances while playing, freezes when stale, and reconciles on refresh', async () => {
    vi.useFakeTimers()
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    let requests = 0
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/sonos/groups') return jsonResponse(groups)
      requests++
      if (requests === 2) return jsonResponse({ title: 'Refresh failed' }, 502)
      return jsonResponse({ ...playback, canSeek: true, playbackState: requests > 2 ? 'PLAYBACK_STATE_PAUSED' : playback.playbackState })
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    expect(screen.getByLabelText('Playback progress')).toHaveAttribute('aria-valuetext', '0:01 of 2:00')
    await act(async () => { await vi.advanceTimersByTimeAsync(15_000) })
    expect(screen.getByText('Playback information may be out of date.')).toBeVisible()
    const frozen = screen.getByLabelText('Playback progress').getAttribute('aria-valuetext')
    await act(async () => { await vi.advanceTimersByTimeAsync(10_000) })
    expect(screen.getByLabelText('Playback progress')).toHaveAttribute('aria-valuetext', frozen)
    await act(async () => { await vi.advanceTimersByTimeAsync(20_000) })
    expect(screen.getByLabelText('Playback progress')).toHaveAttribute('aria-valuetext', '0:01 of 2:00')
    await act(async () => { await vi.advanceTimersByTimeAsync(5_000) })
    expect(screen.getByLabelText('Playback progress')).toHaveAttribute('aria-valuetext', '0:01 of 2:00')
  })

  it('only enables seeking for explicit support and usable progress', async () => {
    let current: Omit<typeof playback, 'positionMillis'> & { positionMillis: number | null, canSeek: boolean | null } =
      { ...playback, canSeek: false }
    vi.mocked(fetch).mockImplementation(async (input) => String(input) === '/api/sonos/groups'
      ? jsonResponse(groups)
      : jsonResponse(current))
    const { unmount } = render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    expect(await screen.findByLabelText('Playback progress')).toBeDisabled()
    unmount()
    current = { ...current, canSeek: null }
    const unknown = render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    expect(await screen.findByLabelText('Playback progress')).toBeDisabled()
    unknown.unmount()
    current = { ...current, canSeek: true, positionMillis: null }
    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    expect(await screen.findByText('Playback progress is unavailable.')).toBeVisible()
    expect(screen.queryByLabelText('Playback progress')).not.toBeInTheDocument()
  })

  it('refreshes confirmed playback after a rejected seek', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    let reads = 0
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path.endsWith('/seek')) return jsonResponse({ title: 'Track changed' }, 409)
      if (path.endsWith('/playback')) {
        reads++
        return jsonResponse({ ...playback, canSeek: true, itemId: 'item-one', positionMillis: reads === 1 ? 1000 : 3000 })
      }
      throw new Error(`Unexpected request: ${path} ${init?.method}`)
    })
    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    const slider = await screen.findByLabelText('Playback progress')
    fireEvent.keyDown(slider, { key: 'ArrowRight' })
    fireEvent.change(slider, { target: { value: '20000' } })
    fireEvent.keyUp(slider, { key: 'ArrowRight' })
    expect(await screen.findByRole('alert')).toHaveTextContent('Track changed')
    expect(slider).toHaveAttribute('aria-valuetext', '0:03 of 2:00')
    const seek = vi.mocked(fetch).mock.calls.find(([input]) => String(input).endsWith('/seek'))
    expect(JSON.parse(String(seek?.[1]?.body))).toEqual({ positionMillis: 20000, itemId: 'item-one' })
  })

  it('does not seek when the track changes while the slider is being dragged', async () => {
    vi.useFakeTimers()
    let itemId = 'item-one'
    vi.mocked(fetch).mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path.endsWith('/playback')) return jsonResponse({ ...playback, canSeek: true, itemId })
      throw new Error(`Unexpected request: ${path}`)
    })

    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    const slider = screen.getByLabelText('Playback progress')
    fireEvent.keyDown(slider, { key: 'ArrowRight' })
    fireEvent.change(slider, { target: { value: '20000' } })

    itemId = 'item-two'
    await act(async () => { await vi.advanceTimersByTimeAsync(15_000) })
    fireEvent.keyUp(slider, { key: 'ArrowRight' })

    expect(screen.getByRole('alert')).toHaveTextContent('The current track changed before seeking.')
    expect(vi.mocked(fetch).mock.calls.some(([input]) => String(input).endsWith('/seek'))).toBe(false)
  })

  it('marks playback stale when a seek cannot be confirmed', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    let reads = 0
    vi.mocked(fetch).mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path.endsWith('/seek')) return new Response(null, { status: 204 })
      if (++reads > 1) return jsonResponse({ title: 'Refresh failed' }, 502)
      return jsonResponse({ ...playback, canSeek: true })
    })
    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    const slider = await screen.findByLabelText('Playback progress')
    fireEvent.keyDown(slider, { key: 'ArrowRight' })
    fireEvent.change(slider, { target: { value: '20000' } })
    fireEvent.keyUp(slider, { key: 'ArrowRight' })
    expect(await screen.findByRole('alert')).toHaveTextContent('could not be confirmed')
    expect(screen.getByText('Playback information may be out of date.')).toBeVisible()
    expect(slider).toBeDisabled()
  })

  it('updates room controls from confirmed state without sending slider changes', async () => {
    let officeVolume = 30
    let muted = false
    let roomReads = 0
    const operations: string[] = []
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path.endsWith('/playback')) return jsonResponse(playback)
      if (path.endsWith('/rooms')) {
        roomReads++
        return jsonResponse([
          { id: 'one', name: 'Office', volume: { volume: officeVolume, muted, fixed: false }, error: null },
          { id: 'two', name: 'Fixed room', volume: { volume: 20, muted: false, fixed: true }, error: null },
          { id: 'three', name: 'Unavailable room', volume: null, error: 'Room volume could not be loaded.' },
        ])
      }
      if (path.endsWith('/rooms/one/volume')) {
        operations.push(path)
        officeVolume = (JSON.parse(String(init?.body)) as { volume: number }).volume
        return new Response(null, { status: 204 })
      }
      if (path.endsWith('/rooms/one/mute')) {
        operations.push(path)
        muted = true
        return new Response(null, { status: 204 })
      }
      throw new Error(`Unexpected request: ${path}`)
    })
    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Room controls' }))
    expect(await screen.findByText('Room volume could not be loaded.')).toBeVisible()
    expect(screen.getByText('Volume is fixed for this room.')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Mute Fixed room' })).toBeEnabled()
    const slider = screen.getByLabelText('Volume: 30')
    fireEvent.change(slider, { target: { value: '40' } })
    fireEvent.change(slider, { target: { value: '50' } })
    expect(operations).toEqual([])
    fireEvent.pointerUp(slider)
    await waitFor(() => expect(operations).toHaveLength(1))
    expect(await screen.findByLabelText('Volume: 50')).toHaveValue('50')
    fireEvent.click(screen.getByRole('button', { name: 'Mute Office' }))
    expect(await screen.findByRole('button', { name: 'Unmute Office' })).toBeEnabled()
    expect(operations).toHaveLength(2)
    expect(roomReads).toBeGreaterThanOrEqual(3)
  })

  it('refreshes room membership after a failed room command', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    let member = true
    vi.mocked(fetch).mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path.endsWith('/playback')) return jsonResponse(playback)
      if (path.endsWith('/rooms')) return jsonResponse(member
        ? [{ id: 'one', name: 'Office', volume: { volume: 30, muted: false, fixed: false }, error: null }]
        : [])
      member = false
      return jsonResponse({ title: 'The room is no longer in the group.' }, 404)
    })
    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Room controls' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Mute Office' }))
    expect(await screen.findByText('The room is no longer in the group.')).toBeVisible()
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Mute Office' })).not.toBeInTheDocument())
  })

  it('honors Retry-After after a rate-limited room command', async () => {
    vi.useFakeTimers()
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    let roomReads = 0
    vi.mocked(fetch).mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/api/sonos/groups') return jsonResponse(groups)
      if (path.endsWith('/playback')) return jsonResponse(playback)
      if (path.endsWith('/rooms')) {
        roomReads++
        return jsonResponse([{ id: 'one', name: 'Office', volume: { volume: 30, muted: false, fixed: false }, error: null }])
      }
      return new Response(JSON.stringify({ title: 'Too many requests' }), {
        status: 429, headers: { 'Retry-After': '60' },
      })
    })
    render(<SonosPlaybackPanel accountId="employee" getApiAccessToken={getApiAccessToken} />)
    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    fireEvent.click(screen.getByRole('button', { name: 'Room controls' }))
    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    fireEvent.click(screen.getByRole('button', { name: 'Mute Office' }))
    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    expect(screen.getByText('Room information may be out of date.')).toBeVisible()
    await act(async () => { await vi.advanceTimersByTimeAsync(59_999) })
    expect(roomReads).toBe(1)
    await act(async () => { await vi.advanceTimersByTimeAsync(1) })
    expect(roomReads).toBe(2)
  })
})
