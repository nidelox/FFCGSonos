import { useCallback, useEffect, useRef, useState } from 'react'
import { MutedIcon, VolumeIcon } from './PlayerIcons'
import {
  PlaybackRequestError,
  apiRequest,
  isAbortError,
  isOptionalString,
  isRecord,
  maximumPlaybackBackoffMs,
  playbackPollIntervalMs,
} from './sonosApi'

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

type RoomControlsProps = {
  groupId: string
  getApiAccessToken: () => Promise<string>
  refreshPlayback: () => Promise<void>
  onError: (error: unknown) => void
}

export default function RoomControls({
  groupId,
  getApiAccessToken,
  refreshPlayback,
  onError,
}: RoomControlsProps) {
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
