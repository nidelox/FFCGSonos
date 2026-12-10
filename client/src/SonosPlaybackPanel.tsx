import { useCallback, useEffect, useRef, useState } from 'react'
import { MutedIcon, NextIcon, PauseIcon, PlayIcon, PreviousIcon, VolumeIcon } from './PlayerIcons'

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
  canSeek: boolean | null
  itemId: string | null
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
    || (value.canSeek !== null && value.canSeek !== undefined && typeof value.canSeek !== 'boolean')
    || !isOptionalString(value.itemId)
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
    canSeek: typeof value.canSeek === 'boolean' ? value.canSeek : null,
    itemId: typeof value.itemId === 'string' ? value.itemId : null,
    currentItem: parseCurrentItem(value.currentItem),
    streamInfo: typeof value.streamInfo === 'string' ? value.streamInfo : null,
    volume,
    muted: value.muted,
    volumeFixed: value.volumeFixed,
  }
}

class PlaybackRequestError extends Error {
  readonly status: number
  readonly stateMayBeStale: boolean
  readonly groups: SonosGroup[] | null
  readonly retryAfterMs: number | null

  constructor(
    message: string,
    stateMayBeStale: boolean,
    groups: SonosGroup[] | null,
    retryAfterMs: number | null,
    status: number,
  ) {
    super(message)
    this.stateMayBeStale = stateMayBeStale
    this.groups = groups
    this.retryAfterMs = retryAfterMs
    this.status = status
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
    response.status,
  )
}

function isAbortError(error: unknown): boolean {
  return error instanceof DOMException && error.name === 'AbortError'
}

function formatTime(milliseconds: number): string {
  const seconds = Math.floor(milliseconds / 1_000)
  const minutes = Math.floor(seconds / 60)
  const hours = Math.floor(minutes / 60)
  return hours > 0
    ? `${hours}:${String(minutes % 60).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`
    : `${minutes}:${String(seconds % 60).padStart(2, '0')}`
}

type Room = {
  id: string
  name: string
  volume: { volume: number, muted: boolean, fixed: boolean } | null
  error: string | null
}

function parseRooms(value: unknown): Room[] {
  if (!Array.isArray(value)) throw new Error('The Sonos room response was invalid.')
  return value.map((room) => {
    if (!isRecord(room) || typeof room.id !== 'string' || typeof room.name !== 'string'
      || !isOptionalString(room.error)) {
      throw new Error('The Sonos room response was invalid.')
    }
    if (room.volume === null && typeof room.error === 'string') {
      return { id: room.id, name: room.name, volume: null, error: room.error }
    }
    const volume = room.volume
    if (!isRecord(volume) || typeof volume.volume !== 'number'
      || !Number.isInteger(volume.volume) || volume.volume < 0 || volume.volume > 100
      || typeof volume.muted !== 'boolean' || typeof volume.fixed !== 'boolean') {
      throw new Error('The Sonos room response was invalid.')
    }
    return {
      id: room.id, name: room.name,
      volume: { volume: volume.volume, muted: volume.muted, fixed: volume.fixed },
      error: null,
    }
  })
}

function RoomControls({ groupId, getApiAccessToken, refreshPlayback, onError }: {
  groupId: string
  getApiAccessToken: () => Promise<string>
  refreshPlayback: () => Promise<void>
  onError: (error: unknown) => void
}) {
  const [rooms, setRooms] = useState<Room[]>([])
  const [drafts, setDrafts] = useState<Record<string, number>>({})
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [stale, setStale] = useState(false)
  const [error, setError] = useState('')
  const busyRef = useRef(false)
  const activeRef = useRef(true)
  const requestVersion = useRef(0)
  const roomsRef = useRef<Room[]>([])
  const pendingVolume = useRef<{ roomId: string, value: number } | null>(null)
  const lastSentVolume = useRef<{ roomId: string, value: number } | null>(null)
  const retryNotBefore = useRef(0)
  const path = `/api/sonos/groups/${encodeURIComponent(groupId)}/rooms`

  const loadRooms = useCallback(async (signal?: AbortSignal) => {
    const version = ++requestVersion.current
    const result = await apiRequest(path, getApiAccessToken, { signal })
    const updated = parseRooms(result)
    if (signal?.aborted || !activeRef.current || version !== requestVersion.current) return
    setRooms(updated)
    roomsRef.current = updated
    setDrafts((existing) => Object.fromEntries(
      Object.entries(existing).filter(([id]) => updated.some((room) => room.id === id && room.volume)),
    ))
    setStale(false)
    setLoading(false)
  }, [getApiAccessToken, path])

  useEffect(() => {
    activeRef.current = true
    const controller = new AbortController()
    let timer: number | undefined
    let failures = 0
    const poll = async () => {
      let retryAfter = 0
      if (!busyRef.current && document.visibilityState !== 'hidden' && Date.now() >= retryNotBefore.current) {
        const version = requestVersion.current + 1
        try {
          await loadRooms(controller.signal)
          if (!controller.signal.aborted && version === requestVersion.current) {
            failures = 0
            setError('')
          }
        } catch (reason) {
          if (controller.signal.aborted || isAbortError(reason)) return
          if (version === requestVersion.current) {
            console.error('Sonos room state could not be loaded.', reason)
            setLoading(false)
            setStale(true)
            setError(reason instanceof Error ? reason.message : 'Room state could not be loaded.')
            if (reason instanceof PlaybackRequestError && reason.groups) onError(reason)
            failures++
            retryAfter = reason instanceof PlaybackRequestError ? reason.retryAfterMs ?? 0 : 0
          }
        }
      }
      if (!controller.signal.aborted) {
        const delay = Math.min(playbackPollIntervalMs * (2 ** failures), maximumPlaybackBackoffMs)
        timer = window.setTimeout(() => void poll(),
          Math.max(delay, retryAfter, retryNotBefore.current - Date.now()))
      }
    }
    void poll()
    return () => {
      activeRef.current = false
      controller.abort()
      if (timer !== undefined) window.clearTimeout(timer)
    }
  }, [loadRooms, onError])

  const clearDraft = (roomId: string, onlyValue?: number) => {
    setDrafts((current) => {
      if (onlyValue !== undefined && current[roomId] !== onlyValue) return current
      const next = { ...current }
      delete next[roomId]
      return next
    })
  }

  const changeRoom = async (room: Room, operation: 'volume' | 'mute', volume?: number) => {
    if (!room.volume || busyRef.current || stale) return
    busyRef.current = true
    requestVersion.current++
    setBusy(true)
    setError('')
    try {
      await apiRequest(`${path}/${encodeURIComponent(room.id)}/${operation}`, getApiAccessToken, {
        method: 'PUT',
        body: JSON.stringify(operation === 'volume'
          ? { volume }
          : { muted: !room.volume.muted }),
      })
      await Promise.all([loadRooms(), refreshPlayback()])
      if (activeRef.current && operation === 'volume') clearDraft(room.id, volume)
    } catch (reason) {
      if (!activeRef.current) return
      console.error('Sonos room control could not be confirmed.', reason)
      clearDraft(room.id)
      setError(reason instanceof Error ? reason.message : 'The room change could not be confirmed.')
      setStale(true)
      if (reason instanceof PlaybackRequestError && reason.groups) onError(reason)
      if (reason instanceof PlaybackRequestError && reason.status === 429) {
        retryNotBefore.current = Date.now() + (reason.retryAfterMs ?? playbackPollIntervalMs * 2)
        return
      }
      try {
        await loadRooms()
      } catch (refreshError) {
        console.error('Sonos room state could not be refreshed.', refreshError)
        if (refreshError instanceof PlaybackRequestError && refreshError.status === 429) {
          retryNotBefore.current = Date.now() + (refreshError.retryAfterMs ?? playbackPollIntervalMs * 2)
        }
        if (activeRef.current) setStale(true)
      }
    } finally {
      busyRef.current = false
      if (activeRef.current) setBusy(false)
    }
  }

  const commitRoomVolume = async (roomId: string, value: number) => {
    const room = roomsRef.current.find((item) => item.id === roomId)
    if (!room?.volume || room.volume.fixed || stale) return
    if (busyRef.current) {
      pendingVolume.current = { roomId, value }
      return
    }
    if (value === room.volume.volume) {
      clearDraft(roomId)
      return
    }

    lastSentVolume.current = { roomId, value }
    await changeRoom(room, 'volume', value)
    const pending = pendingVolume.current
    pendingVolume.current = null
    const sent = lastSentVolume.current
    if (pending && activeRef.current && !(pending.roomId === sent?.roomId && pending.value === sent.value)) {
      await commitRoomVolume(pending.roomId, pending.value)
    }
  }

  return (
    <div className="room-controls" aria-label="Room volume controls">
      {loading && <p role="status">Loading rooms…</p>}
      {!loading && rooms.length === 0 && !error && <p>No rooms are available in this group.</p>}
      {rooms.map((room) => (
        <div className="room-control" key={room.id}>
          <div className="room-control-header">
            <h3>{room.name}</h3>
            {room.volume && (
              <button type="button" className="icon-button small" disabled={busy || stale}
                aria-label={`${room.volume.muted ? 'Unmute' : 'Mute'} ${room.name}`}
                onClick={() => void changeRoom(room, 'mute')}>
                {room.volume.muted ? <MutedIcon /> : <VolumeIcon />}
              </button>
            )}
          </div>
          {room.volume ? (
            <>
              <label htmlFor={`room-volume-${room.id}`}>Volume: {drafts[room.id] ?? room.volume.volume}</label>
              <input id={`room-volume-${room.id}`} type="range" min="0" max="100"
                value={drafts[room.id] ?? room.volume.volume}
                onChange={(event) => setDrafts((current) => ({ ...current, [room.id]: Number(event.target.value) }))}
                onPointerUp={(event) => void commitRoomVolume(room.id, Number(event.currentTarget.value))}
                onClick={(event) => void commitRoomVolume(room.id, Number(event.currentTarget.value))}
                onKeyUp={(event) => void commitRoomVolume(room.id, Number(event.currentTarget.value))}
                onBlur={(event) => void commitRoomVolume(room.id, Number(event.currentTarget.value))}
                onPointerCancel={() => clearDraft(room.id)}
                disabled={stale || room.volume.fixed} />
              {room.volume.fixed && <p>Volume is fixed for this room.</p>}
            </>
          ) : <p role="alert">{room.error}</p>}
        </div>
      ))}
      {stale && <p role="status">Room information may be out of date.</p>}
      {error && <p className="error-message" role="alert">{error}</p>}
    </div>
  )
}

export default function SonosPlaybackPanel({ accountId, getApiAccessToken }: SonosPlaybackPanelProps) {
  const [groups, setGroups] = useState<SonosGroup[]>([])
  const [selectedGroupId, setSelectedGroupId] = useState('')
  const [playback, setPlayback] = useState<SonosPlayback | null>(null)
  const [observedAt, setObservedAt] = useState(0)
  const [clock, setClock] = useState(0)
  const [seekDraft, setSeekDraft] = useState<number | null>(null)
  const [roomsOpen, setRoomsOpen] = useState(false)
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
  const seekDraftRef = useRef<number | null>(null)
  const volumeDraftActive = useRef(false)
  const pendingVolume = useRef<number | null>(null)
  const lastSentVolume = useRef<number | null>(null)
  const seekTrackRef = useRef<{ groupId: string, itemId: string | null } | null>(null)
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

  const confirmPlayback = useCallback((confirmed: SonosPlayback) => {
    const now = Date.now()
    setPlayback(confirmed)
    setObservedAt(now)
    setClock(now)
    if (!volumeDraftActive.current) setVolumeInput(confirmed.volume)
  }, [])

  useEffect(() => {
    if (playback?.playbackState !== 'PLAYBACK_STATE_PLAYING' || isStale || !isPageVisible) return
    const timer = window.setInterval(() => setClock(Date.now()), 1_000)
    return () => window.clearInterval(timer)
  }, [playback?.playbackState, isStale, isPageVisible])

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
      seekDraftRef.current = null
      seekTrackRef.current = null
      setSeekDraft(null)
      selectedGroupRef.current = next
      setSelectedGroupId(next)
      setPlayback(null)
      setIsStale(false)
    }
  }, [preferenceKey])

  const refreshGroups = useCallback(async (signal?: AbortSignal) => {
    try {
      const result = await apiRequest('/api/sonos/groups', getApiAccessToken, { signal })
      const updatedGroups = parseGroups(result)
      if (signal?.aborted) return

      reconcileGroups(updatedGroups)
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
      setIsStale(true)
    } else {
      setIsStale(error instanceof PlaybackRequestError
        ? error.stateMayBeStale
        : true)
    }

    setErrorMessage(error instanceof Error ? error.message : fallback)
    setNotice('')
  }, [reconcileGroups])

  const refreshAfterRoomChange = useCallback(async () => {
    const groupId = selectedGroupRef.current
    const version = ++playbackRequestVersion.current
    try {
      const current = await fetchPlayback(groupId)
      if (version === playbackRequestVersion.current) {
        confirmPlayback(current)
        setIsStale(false)
      }
    } catch (error) {
      if (version === playbackRequestVersion.current) {
        handlePlaybackError(error, 'Playback information could not be refreshed.')
      }
      throw error
    }
  }, [confirmPlayback, fetchPlayback, handlePlaybackError])

  const handleRoomError = useCallback((error: unknown) => {
    handlePlaybackError(error, 'Room information could not be loaded.')
  }, [handlePlaybackError])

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
          confirmPlayback(currentPlayback)
          setErrorMessage('')
          setNotice('')
          setIsStale(false)
          failureCount = 0
        }
      } catch (error) {
        if (!active || controller.signal.aborted || isAbortError(error)) return
        if (requestVersion === playbackRequestVersion.current) {
          handlePlaybackError(error, 'Playback information could not be loaded.')
          setIsStale(true)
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
  }, [confirmPlayback, fetchPlayback, handlePlaybackError, isPageVisible, selectedGroupId])

  const runPlaybackAction = async (
    action: () => Promise<void>,
    successMessage: string,
  ) => {
    if (!selectedGroupId) return false
    setIsBusy(true)
    isBusyRef.current = true
    setErrorMessage('')
    setNotice('')
    const groupId = selectedGroupId
    const requestVersion = ++playbackRequestVersion.current
    try {
      await action()
      const latestPlayback = await fetchPlayback(groupId)
      if (requestVersion !== playbackRequestVersion.current) return false
      confirmPlayback(latestPlayback)
      setIsStale(false)
      setNotice(successMessage)
      return true
    } catch (error) {
      handlePlaybackError(error, 'The command could not be confirmed. Playback information may be stale.')
      return false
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

  const applyVolume = (volume: number) =>
    runPlaybackAction(async () => {
      await apiRequest(
        `/api/sonos/groups/${encodeURIComponent(selectedGroupId)}/volume`,
        getApiAccessToken,
        { method: 'PUT', body: JSON.stringify({ volume }) },
      )
    }, 'Volume updated.')

  const commitVolume = async (value: number, afterPending = false) => {
    if (!playback || playback.volumeFixed || isStale) return
    if (isBusyRef.current) {
      pendingVolume.current = value
      return
    }

    if (!afterPending && value === playback.volume) {
      volumeDraftActive.current = false
      setVolumeInput(playback.volume)
      return
    }

    lastSentVolume.current = value
    volumeDraftActive.current = false
    const succeeded = await applyVolume(value)
    const pending = pendingVolume.current
    pendingVolume.current = null
    if (succeeded && pending !== null && pending !== lastSentVolume.current) {
      await commitVolume(pending, true)
    } else {
      volumeDraftActive.current = false
      if (!succeeded) setVolumeInput(playback.volume)
    }
  }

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
    seekDraftRef.current = null
    seekTrackRef.current = null
    setSeekDraft(null)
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
  const duration = playback?.currentItem?.durationMillis
  const hasProgress = playback !== null && playback.positionMillis !== null
    && playback.positionMillis >= 0 && duration !== null && duration !== undefined
    && duration > 0 && playback.positionMillis <= duration
  const position = hasProgress
    ? Math.min(duration, playback.positionMillis! + (isPlaying ? Math.max(0, clock - observedAt) : 0))
    : null
  const canSeek = hasProgress && playback?.canSeek === true && !isStale && !isBusy
    && duration <= 2_147_483_647 && isPageVisible

  const startSeek = () => {
    if (playback && !seekTrackRef.current) {
      seekTrackRef.current = { groupId: selectedGroupId, itemId: playback.itemId }
    }
  }

  const commitSeek = async () => {
    const target = seekDraftRef.current
    const track = seekTrackRef.current
    seekDraftRef.current = null
    seekTrackRef.current = null
    setSeekDraft(null)
    if (target === null || !track) return
    if (!playback || !canSeek) {
      setErrorMessage('Seeking is no longer available. Refresh playback and try again.')
      return
    }
    if (track.groupId !== selectedGroupId || track.itemId !== playback.itemId) {
      setErrorMessage('The current track changed before seeking. Please try again.')
      return
    }

    isBusyRef.current = true
    setIsBusy(true)
    setErrorMessage('')
    setNotice('')
    const version = ++playbackRequestVersion.current
    let commandError: unknown = null
    try {
      await apiRequest(`/api/sonos/groups/${encodeURIComponent(track.groupId)}/seek`, getApiAccessToken, {
        method: 'POST',
        body: JSON.stringify({ positionMillis: Math.round(target), itemId: track.itemId }),
      })
    } catch (error) {
      commandError = error
      console.error('Sonos seek failed.', error)
    }
    try {
      const confirmed = await fetchPlayback(track.groupId)
      if (version !== playbackRequestVersion.current) return
      confirmPlayback(confirmed)
      setIsStale(false)
      if (commandError) {
        setErrorMessage(commandError instanceof Error ? commandError.message : 'The seek failed.')
      } else {
        setNotice('Playback position updated.')
      }
    } catch (error) {
      if (version !== playbackRequestVersion.current) return
      console.error('Sonos playback could not be confirmed after seeking.', error)
      setIsStale(true)
      setErrorMessage(commandError
        ? 'The seek failed and playback could not be refreshed.'
        : 'The seek could not be confirmed. Playback information may be stale.')
    } finally {
      isBusyRef.current = false
      setIsBusy(false)
    }
  }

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

          {position !== null && duration != null ? (
            <div className="progress-control">
              <label htmlFor="sonos-progress">Playback progress</label>
              <input
                id="sonos-progress"
                type="range"
                min="0"
                max={duration}
                step="1000"
                value={seekDraft ?? position}
                aria-valuetext={`${formatTime(seekDraft ?? position)} of ${formatTime(duration)}`}
                disabled={!canSeek}
                onPointerDown={startSeek}
                onKeyDown={startSeek}
                onChange={(event) => {
                  startSeek()
                  const value = Number(event.target.value)
                  seekDraftRef.current = value
                  setSeekDraft(value)
                }}
                onPointerUp={() => void commitSeek()}
                onClick={() => void commitSeek()}
                onPointerCancel={() => {
                  seekDraftRef.current = null
                  seekTrackRef.current = null
                  setSeekDraft(null)
                }}
                onKeyUp={() => void commitSeek()}
                onBlur={() => void commitSeek()}
              />
              <div className="progress-times">
                <span>{formatTime(seekDraft ?? position)}</span>
                <span>{formatTime(duration)}</span>
              </div>
              {!canSeek && <p>Seeking is unavailable for this playback.</p>}
            </div>
          ) : <p>Playback progress is unavailable.</p>}

          <div className="playback-controls" role="group" aria-label="Playback controls">
            <button type="button" className="icon-button" aria-label="Previous"
              onClick={() => void sendCommand('skip-previous', 'Playback updated.')}
              disabled={!canPlay || playback.canSkipBack === false}>
              <PreviousIcon />
            </button>
            <button type="button" className="icon-button primary" aria-label={isPlaying ? 'Pause' : 'Play'}
              onClick={() => void sendCommand(isPlaying ? 'pause' : 'play', 'Playback updated.')}
              disabled={!canPlay || (isPlaying && playback.canPause === false)}>
              {isPlaying ? <PauseIcon /> : <PlayIcon />}
            </button>
            <button type="button" className="icon-button" aria-label="Next"
              onClick={() => void sendCommand('skip-next', 'Playback updated.')}
              disabled={!canPlay || playback.canSkip === false}>
              <NextIcon />
            </button>
          </div>

          <div className="volume-control">
            <label htmlFor="sonos-volume">Group volume: {volumeInput}</label>
            <div className="volume-row">
              <button type="button" className="icon-button small" aria-label={playback.muted ? 'Unmute' : 'Mute'}
                onClick={() => void toggleMute()} disabled={!canPlay}>
                {playback.muted ? <MutedIcon /> : <VolumeIcon />}
              </button>
              <input
                id="sonos-volume"
                type="range"
                min="0"
                max="100"
                step="1"
                value={volumeInput}
                onChange={(event) => {
                  volumeDraftActive.current = true
                  setVolumeInput(Number(event.target.value))
                }}
                onPointerUp={(event) => void commitVolume(Number(event.currentTarget.value))}
                onClick={(event) => void commitVolume(Number(event.currentTarget.value))}
                onKeyUp={(event) => void commitVolume(Number(event.currentTarget.value))}
                onBlur={(event) => void commitVolume(Number(event.currentTarget.value))}
                onPointerCancel={() => {
                  volumeDraftActive.current = false
                  setVolumeInput(playback.volume)
                }}
                disabled={playback.volumeFixed}
              />
            </div>
            {playback.volumeFixed && <p>Volume is fixed for this group.</p>}
          </div>
          <div>
            <button type="button" className="pill-button" aria-expanded={roomsOpen}
              onClick={() => setRoomsOpen((open) => !open)}>
              {roomsOpen ? 'Hide room controls' : 'Room controls'}
            </button>
            {roomsOpen && (
              <RoomControls key={selectedGroupId} groupId={selectedGroupId}
                getApiAccessToken={getApiAccessToken}
                refreshPlayback={refreshAfterRoomChange}
                onError={handleRoomError} />
            )}
          </div>
        </div>
      )}

      {isStale && <p className="stale-message" role="status">Playback information may be out of date.</p>}
      {errorMessage && <p className="error-message" role="alert">{errorMessage}</p>}
      {notice && <p role="status">{notice}</p>}
    </section>
  )
}
