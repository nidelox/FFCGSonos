import { useCallback, useEffect, useState } from 'react'

type ConnectionStatus = {
  status: 'notConnected' | 'connected' | 'reauthorizationRequired' | 'temporarilyUnavailable'
  householdId: string | null
}

type HouseholdSelection = {
  status: 'selectionRequired' | 'connected'
  householdId: string | null
  households: string[]
}

type SonosConnectionPanelProps = {
  getApiAccessToken: () => Promise<string>
  navigate?: (url: string) => void
  open?: boolean
}

async function parseConnectionStatus(response: Response): Promise<ConnectionStatus> {
  const result = await response.json() as Partial<ConnectionStatus>
  if (
    result.status !== 'notConnected'
    && result.status !== 'connected'
    && result.status !== 'reauthorizationRequired'
    && result.status !== 'temporarilyUnavailable'
  ) {
    throw new Error('The connection status response was invalid.')
  }

  if (result.householdId !== null && typeof result.householdId !== 'string') {
    throw new Error('The connection status response was invalid.')
  }

  return { status: result.status, householdId: result.householdId ?? null }
}

async function parseHouseholdSelection(response: Response): Promise<HouseholdSelection> {
  const result = await response.json() as Partial<HouseholdSelection>
  if (
    (result.status !== 'selectionRequired' && result.status !== 'connected')
    || !Array.isArray(result.households)
    || !result.households.every((household) => typeof household === 'string')
    || (result.householdId !== null && typeof result.householdId !== 'string')
  ) {
    throw new Error('The household selection response was invalid.')
  }

  return {
    status: result.status,
    householdId: result.householdId ?? null,
    households: result.households,
  }
}

function getCallbackMessage(result: string): string {
  switch (result) {
    case 'cancelled':
      return 'Sonos authorization was cancelled. The existing connection was not changed.'
    case 'expired':
      return 'The Sonos authorization request expired. Start the connection process again.'
    case 'invalid':
      return 'The Sonos authorization response could not be verified. Start the connection process again.'
    case 'failed':
      return 'Sonos authorization did not complete. The existing connection was not changed.'
    default:
      return 'Sonos authorization did not complete. The existing connection was not changed.'
  }
}

export default function SonosConnectionPanel({
  getApiAccessToken,
  navigate = (url) => window.location.assign(url),
  open = true,
}: SonosConnectionPanelProps) {
  const [connectionStatus, setConnectionStatus] = useState<ConnectionStatus | null>(null)
  const [isAdministrator, setIsAdministrator] = useState(false)
  const [households, setHouseholds] = useState<string[]>([])
  const [selectedHousehold, setSelectedHousehold] = useState('')
  const [isBusy, setIsBusy] = useState(false)
  const [errorMessage, setErrorMessage] = useState('')
  const [notice, setNotice] = useState('')
  const [retryCount, setRetryCount] = useState(0)
  const [authorizationResult] = useState(
    () => new URLSearchParams(window.location.search).get('sonosAuthorization'),
  )

  const apiRequest = useCallback(async (path: string, init?: RequestInit) => {
    const token = await getApiAccessToken()
    const headers = new Headers(init?.headers)
    headers.set('Authorization', `Bearer ${token}`)
    if (init?.body && !headers.has('Content-Type')) {
      headers.set('Content-Type', 'application/json')
    }

    return fetch(path, {
      ...init,
      headers,
      credentials: 'same-origin',
    })
  }, [getApiAccessToken])

  const refreshConnectionStatus = useCallback(async () => {
    const response = await apiRequest('/api/sonos/connection')
    if (!response.ok) {
      throw new Error(`Connection status request failed with HTTP ${response.status}.`)
    }

    setConnectionStatus(await parseConnectionStatus(response))
  }, [apiRequest])

  const loadHouseholds = useCallback(async () => {
    const response = await apiRequest('/api/sonos/authorization/households')
    if (!response.ok) {
      throw new Error(`Household discovery failed with HTTP ${response.status}.`)
    }

    const selection = await parseHouseholdSelection(response)
    if (selection.status === 'selectionRequired') {
      setHouseholds(selection.households)
      setSelectedHousehold(selection.households[0] ?? '')
      setNotice('Choose the household used by the office before completing the connection.')
      return
    }

    setHouseholds([])
    setSelectedHousehold('')
    setNotice('The office Sonos connection is ready.')
    await refreshConnectionStatus()
  }, [apiRequest, refreshConnectionStatus])

  const clearAuthorizationResult = () => {
    const currentUrl = new URL(window.location.href)
    currentUrl.searchParams.delete('sonosAuthorization')
    window.history.replaceState(null, '', `${currentUrl.pathname}${currentUrl.search}${currentUrl.hash}`)
  }

  useEffect(() => {
    let active = true
    const loadStatus = async () => {
      setErrorMessage('')
      let completingAuthorization = false
      try {
        const administratorResponse = await apiRequest('/api/access/administrator')
        if (administratorResponse.status === 403) {
          if (active) setIsAdministrator(false)
        } else if (!administratorResponse.ok) {
          throw new Error(`Administrator access check failed with HTTP ${administratorResponse.status}.`)
        } else if (active) {
          setIsAdministrator(true)
        }

        await refreshConnectionStatus()
        if (!active) return

        if (authorizationResult) {
          if (authorizationResult === 'complete') {
            if (administratorResponse.ok) {
              completingAuthorization = true
              await loadHouseholds()
              clearAuthorizationResult()
            } else {
              setNotice('Sonos authorization completed. An administrator must finish the connection.')
              clearAuthorizationResult()
            }
          } else {
            setNotice(getCallbackMessage(authorizationResult))
            clearAuthorizationResult()
          }
        }
      } catch (error) {
        if (!active) return
        console.error('Sonos connection status could not be loaded.', error)
        setErrorMessage(completingAuthorization
          ? 'Sonos authorization completed, but household discovery could not finish. Please try again.'
          : 'Sonos connection status could not be loaded. Please try again.')
      }
    }

    void loadStatus()
    return () => {
      active = false
    }
  }, [apiRequest, authorizationResult, loadHouseholds, refreshConnectionStatus, retryCount])

  const beginAuthorization = async () => {
    setIsBusy(true)
    setErrorMessage('')
    setNotice('')
    try {
      const response = await apiRequest('/api/sonos/authorization/start', { method: 'POST' })
      if (!response.ok) {
        throw new Error(`Sonos connection could not be started (HTTP ${response.status}).`)
      }

      const result = await response.json() as { authorizationUrl?: unknown }
      if (typeof result.authorizationUrl !== 'string' || !URL.canParse(result.authorizationUrl)) {
        throw new Error('The Sonos authorization response was invalid.')
      }

      navigate(result.authorizationUrl)
    } catch (error) {
      console.error('Sonos authorization could not be started.', error)
      setErrorMessage('Sonos authorization could not be started. Please try again.')
      setIsBusy(false)
    }
  }

  const selectHousehold = async () => {
    setIsBusy(true)
    setErrorMessage('')
    setNotice('')
    try {
      const response = await apiRequest('/api/sonos/authorization/households', {
        method: 'POST',
        body: JSON.stringify({ householdId: selectedHousehold }),
      })
      if (!response.ok) {
        throw new Error(`Household selection failed with HTTP ${response.status}.`)
      }

      setHouseholds([])
      setSelectedHousehold('')
      setNotice('The office Sonos connection is ready.')
      await refreshConnectionStatus()
    } catch (error) {
      console.error('Sonos household could not be selected.', error)
      setErrorMessage('The household could not be selected. The existing connection was not changed.')
    } finally {
      setIsBusy(false)
    }
  }

  const cancelHouseholdSelection = async () => {
    setIsBusy(true)
    setErrorMessage('')
    setNotice('')
    try {
      const response = await apiRequest('/api/sonos/authorization/pending', { method: 'DELETE' })
      if (!response.ok) {
        throw new Error(`Pending authorization could not be cancelled (HTTP ${response.status}).`)
      }

      setHouseholds([])
      setSelectedHousehold('')
      setNotice('Pending Sonos authorization was cancelled. The existing connection was not changed.')
      await refreshConnectionStatus()
    } catch (error) {
      console.error('Pending Sonos authorization could not be cancelled.', error)
      setErrorMessage('The pending connection could not be cancelled. Please try again.')
    } finally {
      setIsBusy(false)
    }
  }

  return (
    <section className="status-card connection-card" aria-live="polite"
      hidden={!open && !notice && !errorMessage && households.length === 0
        && (connectionStatus === null || connectionStatus.status === 'connected')}>
      <h2>Office Sonos connection</h2>
      {connectionStatus === null ? (
        <p role="status">Loading connection status…</p>
      ) : connectionStatus.status === 'notConnected' ? (
        <p role="status">The office Sonos system has not been connected.</p>
      ) : connectionStatus.status === 'connected' ? (
        <p role="status">
          Connected to household <strong>{connectionStatus.householdId}</strong>.
        </p>
      ) : connectionStatus.status === 'reauthorizationRequired' ? (
        <p role="status">The Sonos authorization has expired. An administrator must reconnect the account.</p>
      ) : (
        <p role="status">The Sonos service is temporarily unavailable. The connection status could not be verified.</p>
      )}

      {notice && <p role="status">{notice}</p>}
      {errorMessage && <p className="error-message" role="alert">{errorMessage}</p>}
      {errorMessage && (
        <button type="button" onClick={() => setRetryCount((count) => count + 1)} disabled={isBusy}>
          Try again
        </button>
      )}

      {households.length > 0 && (
        <div className="household-selection">
          <label htmlFor="sonos-household">Office household</label>
          <select
            id="sonos-household"
            value={selectedHousehold}
            onChange={(event) => setSelectedHousehold(event.target.value)}
            disabled={isBusy}
          >
            {households.map((household) => (
              <option key={household} value={household}>{household}</option>
            ))}
          </select>
          <div className="connection-actions">
            <button type="button" onClick={selectHousehold} disabled={isBusy || !selectedHousehold}>
              Connect selected household
            </button>
            <button className="secondary-button" type="button" onClick={cancelHouseholdSelection} disabled={isBusy}>
              Cancel
            </button>
          </div>
        </div>
      )}

      {isAdministrator && households.length === 0 && connectionStatus !== null && (
        <div className="connection-actions">
          {(connectionStatus.status === 'notConnected' || connectionStatus.status === 'connected'
            || connectionStatus.status === 'reauthorizationRequired') && (
            <button type="button" onClick={beginAuthorization} disabled={isBusy}>
              {connectionStatus.status === 'notConnected' ? 'Connect Sonos' : 'Reconnect Sonos'}
            </button>
          )}
          {connectionStatus.status === 'temporarilyUnavailable' && (
            <button type="button" onClick={() => setRetryCount((count) => count + 1)} disabled={isBusy}>
              Retry connection status
            </button>
          )}
        </div>
      )}

      {!isAdministrator && connectionStatus?.status === 'notConnected' && (
        <p>An administrator must connect the office Sonos system before it can be used.</p>
      )}
      {!isAdministrator && connectionStatus?.status === 'reauthorizationRequired' && (
        <p>Ask an administrator to reconnect the office Sonos account.</p>
      )}
    </section>
  )
}
