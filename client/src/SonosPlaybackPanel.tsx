import { useCallback, useEffect, useRef, useState } from 'react'

type SonosGroup = {
  id: string
  name: string
  playbackState: string | null
  playerIds: string[]
}

type SonosCurrentItem = {
  title: string | null
  artist: string | null
  album: string | null
  imageUrl: string | null
  serviceName: string | null
  durationMillis: number | null
}

type SonosPlayback = {
  groupId: string
  playbackState: string
  positionMillis: number | null
  canSkip: boolean | null
  canSkipBack: boolean | null
  canPause: boolean | null
  currentItem: SonosCurrentItem | null
  streamInfo: string | null
  volume: number
  muted: boolean
  volumeFixed: boolean
}

type SonosPlaybackPanelProps = {
  accountId: string
  getApiAccessToken: () => Promise<string>
}

const playbackPollIntervalMs = 15_000
const maximumPlaybackBackoffMs = 120_000

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function isOptionalString(value: unknown): value is string | null | undefined {
  return value === null || value === undefined || typeof value === 'string'
}

function parseGroups(value: unknown): SonosGroup[] {
  if (!Array.isArray(value)) {
    throw new Error('The Sonos group response was invalid.')
  }

  return value.map((group) => {
    if (
      !isRecord(group)
      || typeof group.id !== 'string'
      || typeof group.name !== 'string'
      || !isOptionalString(group.playbackState)
      || !Array.isArray(group.playerIds)
      || !group.playerIds.every((playerId) => typeof playerId === 'string')
    ) {
      throw new Error('The Sonos group response was invalid.')
    }

    return {
      id: group.id,
      name: group.name,
      playbackState: typeof group.playbackState === 'string' ? group.playbackState : null,
      playerIds: group.playerIds.filter((playerId): playerId is string => typeof playerId === 'string'),
    }
  })
}

function parseCurrentItem(value: unknown): SonosCurrentItem | null {
  if (value === null || value === undefined) return null

  if (
    !isRecord(value)
    || !isOptionalString(value.title)
    || !isOptionalString(value.artist)
    || !isOptionalString(value.album)
    || !isOptionalString(value.imageUrl)
    || !isOptionalString(value.serviceName)
    || (value.durationMillis !== null
      && value.durationMillis !== undefined
      && (typeof value.durationMillis !== 'number' || !Number.isFinite(value.durationMillis)))
  ) {
    throw new Error('The Sonos playback response was invalid.')
  }

  const optionalString = (item: unknown) => typeof item === 'string' ? item : null
  return {
    title: optionalString(value.title),
    artist: optionalString(value.artist),
    album: optionalString(value.album),
    imageUrl: optionalString(value.imageUrl),
    serviceName: optionalString(value.serviceName),
    durationMillis: typeof value.durationMillis === 'number' ? value.durationMillis : null,
  }
}

function parsePlayback(value: unknown): SonosPlayback {
  const volume = isRecord(value) ? value.volume : undefined
  if (
    !isRecord(value)
    || typeof value.groupId !== 'string'
    || typeof value.playbackState !== 'string'
    || (value.positionMillis !== null
      && value.positionMillis !== undefined
      && (typeof value.positionMillis !== 'number' || !Number.isFinite(value.positionMillis)))
    || (value.canSkip !== null && value.canSkip !== undefined && typeof value.canSkip !== 'boolean')
    || (value.canSkipBack !== null && value.canSkipBack !== undefined && typeof value.canSkipBack !== 'boolean')
    || (value.canPause !== null && value.canPause !== undefined && typeof value.canPause !== 'boolean')
    || typeof volume !== 'number'
    || !Number.isInteger(volume)
    || volume < 0
    || volume > 100
    || typeof value.muted !== 'boolean'
    || typeof value.volumeFixed !== 'boolean'
    || !isOptionalString(value.streamInfo)
  ) {
    throw new Error('The Sonos playback response was invalid.')
  }

  return {
    groupId: value.groupId,
    playbackState: value.playbackState,
    positionMillis: typeof value.positionMillis === 'number' ? value.positionMillis : null,
    canSkip: typeof value.canSkip === 'boolean' ? value.canSkip : null,
    canSkipBack: typeof value.canSkipBack === 'boolean' ? value.canSkipBack : null,
    canPause: typeof value.canPause === 'boolean' ? value.canPause : null,
    currentItem: parseCurrentItem(value.currentItem),
    streamInfo: typeof value.streamInfo === 'string' ? value.streamInfo : null,
    volume,
    muted: value.muted,
    volumeFixed: value.volumeFixed,
  }
}

class PlaybackRequestError extends Error {
  readonly stateMayBeStale: boolean
  readonly groups: SonosGroup[] | null
  readonly retryAfterMs: number | null

  constructor(
    message: string,
    stateMayBeStale: boolean,
    groups: SonosGroup[] | null,
    retryAfterMs: number | null,
  ) {
    super(message)
    this.stateMayBeStale = stateMayBeStale
    this.groups = groups
    this.retryAfterMs = retryAfterMs
  }
}

function parseRetryAfter(value: string | null): number | null {
  if (!value) return null

  const seconds = Number(value)
  if (Number.isFinite(seconds) && seconds >= 0) return seconds * 1000

  const retryAt = Date.parse(value)
  return Number.isNaN(retryAt) ? null : Math.max(0, retryAt - Date.now())
}

async function apiRequest(
  path: string,
  getApiAccessToken: () => Promise<string>,
  init: RequestInit = {},
): Promise<unknown> {
  const token = await getApiAccessToken()
  const headers = new Headers(init.headers)
  headers.set('Authorization', `Bearer ${token}`)
  if (init.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }

  const response = await fetch(path, {
    ...init,
    headers,
    credentials: 'same-origin',
  })

  if (response.ok) {
    return response.status === 204 ? null : response.json() as Promise<unknown>
  }

  const responseText = await response.text()
  let problem: unknown
  if (responseText) {
    try {
      problem = JSON.parse(responseText) as unknown
    } catch (error) {
      if (!(error instanceof SyntaxError)) throw error
    }
  }

  const title = isRecord(problem) && typeof problem.title === 'string'
    ? problem.title
    : `The Sonos request failed with HTTP ${response.status}.`
  const groups = isRecord(problem) && problem.groups !== undefined
    ? parseGroups(problem.groups)
    : null
  const stateMayBeStale = isRecord(problem) && problem.stateMayBeStale === true
  throw new PlaybackRequestError(
    title,
    stateMayBeStale,
    groups,
    parseRetryAfter(response.headers.get('Retry-After')),
  )
}

function isAbortError(error: unknown): boolean {
  return error instanceof DOMException && error.name === 'AbortError'
}

export default function SonosPlaybackPanel({ accountId, getApiAccessToken }: SonosPlaybackPanelProps) {
  const [groups, setGroups] = useState<SonosGroup[]>([])
  const [selectedGroupId, setSelectedGroupId] = useState('')
  const [playback, setPlayback] = useState<SonosPlayback | null>(null)
  const [volumeInput, setVolumeInput] = useState(0)
  const [isLoadingGroups, setIsLoadingGroups] = useState(true)
  const [isBusy, setIsBusy] = useState(false)
  const [isStale, setIsStale] = useState(false)
  const [errorMessage, setErrorMessage] = useState('')
  const [notice, setNotice] = useState('')
  const groupsRef = useRef<SonosGroup[]>([])
  const selectedGroupRef = useRef('')
  const playbackRequestVersion = useRef(0)
  const isBusyRef = useRef(false)
  const preferenceKey = `sonos.selectedGroup.${accountId}`
  const initialPreference = useRef<string | null | undefined>(undefined)
  const [isPageVisible, setIsPageVisible] = useState(
    () => typeof document === 'undefined' || document.visibilityState !== 'hidden',
  )

  useEffect(() => {
    const updateVisibility = () => setIsPageVisible(document.visibilityState !== 'hidden')
    document.addEventListener('visibilitychange', updateVisibility)
    return () => document.removeEventListener('visibilitychange', updateVisibility)
  }, [])

  const reconcileGroups = useCallback((updatedGroups: SonosGroup[]) => {
    if (initialPreference.current === undefined) {
      try {
        initialPreference.current = localStorage.getItem(preferenceKey)
      } catch (error) {
        console.error('The saved Sonos group could not be read.', error)
        initialPreference.current = null
      }
    }

    const current = selectedGroupRef.current
    const preferred = current || initialPreference.current
    const next = updatedGroups.some((group) => group.id === preferred)
      ? preferred || ''
      : updatedGroups.length === 1 ? updatedGroups[0].id : ''
    initialPreference.current = null
    setGroups(updatedGroups)
    groupsRef.current = updatedGroups
    if (next !== current) {
      playbackRequestVersion.current++
      selectedGroupRef.current = next
      setSelectedGroupId(next)
      setPlayback(null)
    }
  }, [preferenceKey])

  const refreshGroups = useCallback(async (signal?: AbortSignal) => {
    try {
      const result = await apiRequest('/api/sonos/groups', getApiAccessToken, { signal })
      const updatedGroups = parseGroups(result)
      if (signal?.aborted) return

      reconcileGroups(updatedGroups)
      setIsStale(false)
    } catch (error) {
      if (signal?.aborted || isAbortError(error)) return
      console.error('Sonos groups could not be loaded.', error)
      setErrorMessage(error instanceof Error ? error.message : 'Sonos groups could not be loaded.')
      setIsStale(error instanceof PlaybackRequestError
        ? error.stateMayBeStale
        : groupsRef.current.length > 0)
    }
  }, [getApiAccessToken, reconcileGroups])

  useEffect(() => {
    const controller = new AbortController()
    void refreshGroups(controller.signal).finally(() => {
      if (!controller.signal.aborted) setIsLoadingGroups(false)
    })
    return () => controller.abort()
  }, [refreshGroups])

  const refreshGroupsFromButton = () => {
    setIsLoadingGroups(true)
    setErrorMessage('')
    setNotice('')
    void refreshGroups().finally(() => setIsLoadingGroups(false))
  }

  const fetchPlayback = useCallback(async (groupId: string, signal?: AbortSignal) => {
    const result = await apiRequest(
      `/api/sonos/groups/${encodeURIComponent(groupId)}/playback`,
      getApiAccessToken,
      { signal },
    )
    return parsePlayback(result)
  }, [getApiAccessToken])

  const handlePlaybackError = useCallback((error: unknown, fallback: string) => {
    console.error('Sonos playback could not be completed.', error)
    if (error instanceof PlaybackRequestError && error.groups) {
      reconcileGroups(error.groups)
      setIsStale(false)
    } else {
      setIsStale(error instanceof PlaybackRequestError
        ? error.stateMayBeStale
        : true)
    }

    setErrorMessage(error instanceof Error ? error.message : fallback)
    setNotice('')
  }, [reconcileGroups])

  useEffect(() => {
    if (!selectedGroupId || !isPageVisible) return

    const controller = new AbortController()
    let active = true
    let failureCount = 0
    let timeout: number | undefined

    const pollPlayback = async () => {
      if (isBusyRef.current) {
        timeout = window.setTimeout(() => void pollPlayback(), playbackPollIntervalMs)
        return
      }

      const requestVersion = ++playbackRequestVersion.current
      let retryAfterMs: number | null = null
      try {
        const currentPlayback = await fetchPlayback(selectedGroupId, controller.signal)
        if (
          active
          && !controller.signal.aborted
          && requestVersion === playbackRequestVersion.current
        ) {
          setPlayback(currentPlayback)
          setVolumeInput(currentPlayback.volume)
          setErrorMessage('')
          setNotice('')
          setIsStale(false)
          failureCount = 0
        }
      } catch (error) {
        if (!active || controller.signal.aborted || isAbortError(error)) return
        if (requestVersion === playbackRequestVersion.current) {
          handlePlaybackError(error, 'Playback information could not be loaded.')
          failureCount++
          retryAfterMs = error instanceof PlaybackRequestError ? error.retryAfterMs : null
        }
      }

      if (active && !controller.signal.aborted) {
        const backoffMs = failureCount === 0
          ? playbackPollIntervalMs
          : Math.min(
            playbackPollIntervalMs * (2 ** failureCount),
            maximumPlaybackBackoffMs,
          )
        timeout = window.setTimeout(
          () => void pollPlayback(),
          Math.max(backoffMs, retryAfterMs ?? 0),
        )
      }
    }

    void pollPlayback()
    return () => {
      active = false
      controller.abort()
      if (timeout !== undefined) window.clearTimeout(timeout)
    }
  }, [fetchPlayback, handlePlaybackError, isPageVisible, selectedGroupId])

  const runPlaybackAction = async (
    action: () => Promise<void>,
    successMessage: string,
  ) => {
    if (!selectedGroupId) return
    setIsBusy(true)
    isBusyRef.current = true
    setErrorMessage('')
    setNotice('')
    const groupId = selectedGroupId
    const requestVersion = ++playbackRequestVersion.current
    try {
      await action()
      const latestPlayback = await fetchPlayback(groupId)
      if (requestVersion !== playbackRequestVersion.current) return
      setPlayback(latestPlayback)
      setVolumeInput(latestPlayback.volume)
      setIsStale(false)
      setNotice(successMessage)
    } catch (error) {
      handlePlaybackError(error, 'The command could not be confirmed. Playback information may be stale.')
    } finally {
      isBusyRef.current = false
      setIsBusy(false)
    }
  }

  const sendCommand = (command: string, successMessage: string) =>
    runPlaybackAction(async () => {
      await apiRequest(
        `/api/sonos/groups/${encodeURIComponent(selectedGroupId)}/commands/${command}`,
        getApiAccessToken,
        { method: 'POST' },
      )
    }, successMessage)

  const applyVolume = () =>
    runPlaybackAction(async () => {
      await apiRequest(
        `/api/sonos/groups/${encodeURIComponent(selectedGroupId)}/volume`,
        getApiAccessToken,
        { method: 'PUT', body: JSON.stringify({ volume: volumeInput }) },
      )
    }, 'Volume updated.')

  const toggleMute = () =>
    runPlaybackAction(async () => {
      await apiRequest(
        `/api/sonos/groups/${encodeURIComponent(selectedGroupId)}/mute`,
        getApiAccessToken,
        { method: 'PUT', body: JSON.stringify({ muted: !playback?.muted }) },
      )
    }, playback?.muted ? 'Sound unmuted.' : 'Sound muted.')

  const selectGroup = (groupId: string) => {
    try {
      if (groupId) localStorage.setItem(preferenceKey, groupId)
      else localStorage.removeItem(preferenceKey)
    } catch (error) {
      console.error('The selected Sonos group could not be saved.', error)
    }
    if (groupId === selectedGroupRef.current) return
    playbackRequestVersion.current++
    selectedGroupRef.current = groupId
    setSelectedGroupId(groupId)
    setPlayback(null)
    setIsStale(false)
    setErrorMessage('')
    setNotice('')
  }

  const isLoadingPlayback = Boolean(selectedGroupId && playback === null && !errorMessage)
  const canPlay = playback !== null && !isBusy
  const isPlaying = playback?.playbackState === 'PLAYBACK_STATE_PLAYING'

  return (
    <section className="status-card playback-card" aria-labelledby="playback-heading">
      <h2 id="playback-heading">Playback controls</h2>
      <div className="playback-group-picker">
        <label htmlFor="sonos-group">Speaker group</label>
        <select
          id="sonos-group"
          value={selectedGroupId}
          onChange={(event) => selectGroup(event.target.value)}
          disabled={isLoadingGroups || isBusy}
        >
          <option value="">Select a group</option>
          {groups.map((group) => (
            <option key={group.id} value={group.id}>{group.name}</option>
          ))}
        </select>
        <button
          className="secondary-button"
          type="button"
          onClick={refreshGroupsFromButton}
          disabled={isLoadingGroups || isBusy}
        >
          {isLoadingGroups ? 'Loading groups…' : 'Refresh groups'}
        </button>
      </div>

      {isLoadingGroups && <p role="status">Loading Sonos groups…</p>}
      {!isLoadingGroups && groups.length === 0 && !errorMessage && (
        <p role="status">No existing Sonos groups are available.</p>
      )}
      {!isLoadingGroups && groups.length > 0 && !selectedGroupId && (
        <p role="status">Choose a speaker group to view its playback.</p>
      )}
      {isLoadingPlayback && <p role="status">Loading playback…</p>}

      {playback && (
        <div className="playback-details">
          <p className="playback-state">Playback state: {playback.playbackState}</p>
          <div className="now-playing">
            {playback.currentItem?.imageUrl ? (
              <img
                className="album-art"
                src={playback.currentItem.imageUrl}
                alt={`Album artwork for ${playback.currentItem.title || 'current playback'}`}
              />
            ) : <div className="album-art album-art-placeholder" aria-hidden="true">SONOS</div>}
            <div>
              <h3>Now playing</h3>
              {playback.currentItem?.title ? (
                <p className="track-title">{playback.currentItem.title}</p>
              ) : (
                <p>No track information is available.</p>
              )}
              {playback.currentItem?.artist && <p>{playback.currentItem.artist}</p>}
              {playback.currentItem?.album && <p>{playback.currentItem.album}</p>}
              {playback.currentItem?.serviceName && <p>{playback.currentItem.serviceName}</p>}
            </div>
          </div>

          <div className="playback-controls" role="group" aria-label="Playback controls">
            <button type="button" onClick={() => void sendCommand('skip-previous', 'Playback updated.')}
              disabled={!canPlay || playback.canSkipBack === false}>
              Previous
            </button>
            <button type="button" onClick={() => void sendCommand(isPlaying ? 'pause' : 'play', 'Playback updated.')}
              disabled={!canPlay || (isPlaying && playback.canPause === false)}>
              {isPlaying ? 'Pause' : 'Play'}
            </button>
            <button type="button" onClick={() => void sendCommand('skip-next', 'Playback updated.')}
              disabled={!canPlay || playback.canSkip === false}>
              Next
            </button>
          </div>

          <div className="volume-control">
            <label htmlFor="sonos-volume">Group volume: {volumeInput}</label>
            <input
              id="sonos-volume"
              type="range"
              min="0"
              max="100"
              step="1"
              value={volumeInput}
              onChange={(event) => setVolumeInput(Number(event.target.value))}
              disabled={isBusy || playback.volumeFixed}
            />
            <div className="playback-controls">
              <button type="button" onClick={() => void applyVolume()}
                disabled={!canPlay || playback.volumeFixed || volumeInput === playback.volume}>
                Set volume
              </button>
              <button type="button" onClick={() => void toggleMute()} disabled={!canPlay}>
                {playback.muted ? 'Unmute' : 'Mute'}
              </button>
            </div>
            {playback.volumeFixed && <p>Volume is fixed for this group.</p>}
          </div>
        </div>
      )}

      {isStale && <p className="stale-message" role="status">Playback information may be out of date.</p>}
      {errorMessage && <p className="error-message" role="alert">{errorMessage}</p>}
      {notice && <p role="status">{notice}</p>}
    </section>
  )
}
