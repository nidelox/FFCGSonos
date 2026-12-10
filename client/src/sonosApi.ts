export type SonosGroup = {
  id: string
  name: string
  playbackState: string | null
  playerIds: string[]
}

export const playbackPollIntervalMs = 15_000
export const maximumPlaybackBackoffMs = 120_000

export function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

export function isOptionalString(value: unknown): value is string | null | undefined {
  return value === null || value === undefined || typeof value === 'string'
}

export function parseGroups(value: unknown): SonosGroup[] {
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

export class PlaybackRequestError extends Error {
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

export async function apiRequest(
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

export function isAbortError(error: unknown): boolean {
  return error instanceof DOMException && error.name === 'AbortError'
}
