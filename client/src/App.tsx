import { useCallback, useEffect, useRef, useState } from 'react'
import { InteractionRequiredAuthError, InteractionStatus } from '@azure/msal-browser'
import { useIsAuthenticated, useMsal } from '@azure/msal-react'
import { apiScopes, isIdentityConfigurationComplete } from './authConfig'
import SonosConnectionPanel from './SonosConnectionPanel'
import SonosPlaybackPanel from './SonosPlaybackPanel'
import './App.css'

type AccessState = 'idle' | 'checking' | 'authorized' | 'administrator' | 'denied' | 'error'

function App() {
  const isAuthenticated = useIsAuthenticated()
  const { accounts, inProgress, instance } = useMsal()
  const [accessState, setAccessState] = useState<AccessState>('idle')
  const [accessError, setAccessError] = useState('')
  const [actionError, setActionError] = useState('')
  const [retryCount, setRetryCount] = useState(0)
  const [menuOpen, setMenuOpen] = useState(false)
  const [connectionOpen, setConnectionOpen] = useState(false)
  const [groupPickerTarget, setGroupPickerTarget] = useState<HTMLDivElement | null>(null)
  const menuButtonRef = useRef<HTMLButtonElement>(null)

  const getApiAccessToken = useCallback(async () => {
    const account = accounts[0]
    if (!account) {
      throw new Error('No signed-in account is available.')
    }

    try {
      const token = await instance.acquireTokenSilent({ account, scopes: apiScopes })
      return token.accessToken
    } catch (error) {
      if (error instanceof InteractionRequiredAuthError) {
        await instance.acquireTokenRedirect({ account, scopes: apiScopes })
      }

      throw error
    }
  }, [accounts, instance])

  useEffect(() => {
    if (!isIdentityConfigurationComplete || !isAuthenticated || inProgress !== InteractionStatus.None) {
      setAccessState('idle')
      return
    }

    const account = accounts[0]
    if (!account) {
      setAccessError('No signed-in account is available. Sign in again to continue.')
      setAccessState('error')
      return
    }

    const controller = new AbortController()
    let active = true
    setAccessError('')
    setAccessState('checking')

    const verifyControllerAccess = async () => {
      try {
        const token = await instance.acquireTokenSilent({ account, scopes: apiScopes })
        const response = await fetch('/api/access/controller', {
          headers: { Authorization: `Bearer ${token.accessToken}` },
          signal: controller.signal,
        })

        if (!active) return

        if (response.status === 403) {
          const administratorResponse = await fetch('/api/access/administrator', {
            headers: { Authorization: `Bearer ${token.accessToken}` },
            signal: controller.signal,
          })
          if (!active) return

          if (administratorResponse.ok) {
            setAccessState('administrator')
          } else if (administratorResponse.status === 403) {
            setAccessState('denied')
          } else if (administratorResponse.status === 401) {
            setAccessError('Your sign-in could not be authorized. Sign in again to continue.')
            setAccessState('error')
          } else {
            throw new Error(`Administrator access check failed with HTTP ${administratorResponse.status}.`)
          }
          return
        }

        if (response.status === 401) {
          setAccessError('Your sign-in could not be authorized. Sign in again to continue.')
          setAccessState('error')
          return
        }

        if (!response.ok) {
          throw new Error(`Access check failed with HTTP ${response.status}.`)
        }

        setAccessState('authorized')
      } catch (error) {
        if (!active) return

        if (error instanceof InteractionRequiredAuthError) {
          try {
            await instance.acquireTokenRedirect({ account, scopes: apiScopes })
          } catch (redirectError) {
            console.error('Interactive API token acquisition failed.', redirectError)
            setAccessError('We could not request an API sign-in. Please try again.')
            setAccessState('error')
          }
          return
        }

        console.error('Controller access verification failed.', error)
        setAccessError('We could not verify your controller access. Please try again.')
        setAccessState('error')
      }
    }

    void verifyControllerAccess()

    return () => {
      active = false
      controller.abort()
    }
  }, [accounts, inProgress, instance, isAuthenticated, retryCount])

  const signIn = async () => {
    setActionError('')
    try {
      await instance.loginRedirect({ scopes: apiScopes })
    } catch (error) {
      console.error('Microsoft sign-in could not be started.', error)
      setActionError('We could not start Microsoft sign-in. Please try again.')
    }
  }

  const signOut = async () => {
    setActionError('')
    try {
      await instance.logoutRedirect({ account: accounts[0] })
    } catch (error) {
      console.error('Sign-out could not be started.', error)
      setActionError('We could not sign you out. Please try again.')
    }
  }

  const openGroupPicker = () => {
    setMenuOpen(true)
    window.requestAnimationFrame(() => groupPickerTarget?.querySelector<HTMLSelectElement>('#sonos-group')?.focus())
  }

  return (
    <main className="app-shell">
      <header className="app-header">
        <div>
          <p className="eyebrow">OFFICE AUDIO</p>
          <h1>Sonos Controller</h1>
        </div>
        {isIdentityConfigurationComplete && isAuthenticated && (
          <div className="app-menu">
            <button type="button" className="menu-toggle" ref={menuButtonRef} aria-label="Menu" aria-expanded={menuOpen}
              aria-controls="app-menu-options" onClick={() => setMenuOpen((open) => !open)}>
              <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false" fill="none"
                stroke="currentColor" strokeWidth="2" strokeLinecap="round">
                <path d="M4 6h16M4 12h16M4 18h16" />
              </svg>
            </button>
            <nav id="app-menu-options" className="menu-options" aria-label="Application menu" hidden={!menuOpen}
              onKeyDown={(event) => {
                if (event.key === 'Escape') {
                  setMenuOpen(false)
                  menuButtonRef.current?.focus()
                }
              }}>
              <div ref={setGroupPickerTarget} />
              {(accessState === 'authorized' || accessState === 'administrator') && (
                <button type="button" onClick={() => {
                  setConnectionOpen((open) => !open)
                  setMenuOpen(false)
                }}>
                  Sonos connection
                </button>
              )}
              <button type="button" onClick={() => void signOut()}>Sign out</button>
            </nav>
          </div>
        )}
      </header>

      {!isIdentityConfigurationComplete && (
        <section className="status-card" role="alert">
          <h2>Sign-in is not configured</h2>
          <p>Set the Entra tenant, client ID, and API scope in the local environment before signing in.</p>
        </section>
      )}

      {isIdentityConfigurationComplete && !isAuthenticated && (
        <section className="status-card">
          <h2>Sign in to continue</h2>
          <p>Use your work account to check whether you can control the office Sonos system.</p>
          <button type="button" onClick={signIn} disabled={inProgress !== InteractionStatus.None}>
            Sign in with Microsoft
          </button>
          {actionError && <p className="error-message" role="alert">{actionError}</p>}
        </section>
      )}

      {isIdentityConfigurationComplete && isAuthenticated && (
        <>
          {accessState !== 'authorized' && accessState !== 'administrator' && (
          <section className="status-card" aria-live="polite">
            {inProgress !== InteractionStatus.None || accessState === 'checking' ? (
              <p role="status">Checking your office controller access…</p>
            ) : accessState === 'denied' ? (
              <>
                <h2>Access denied</h2>
                <p>Your account is not assigned the Sonos controller role. Contact an administrator if you need access.</p>
              </>
            ) : accessState === 'error' ? (
              <>
                <h2>Access could not be verified</h2>
                <p className="error-message" role="alert">{accessError}</p>
                <button type="button" onClick={() => setRetryCount((count) => count + 1)}>
                  Try again
                </button>
              </>
            ) : (
              <p role="status">Preparing your session…</p>
            )}
          </section>
          )}
          {actionError && <p className="error-message" role="alert">{actionError}</p>}
          {(accessState === 'authorized' || accessState === 'administrator') && (
            <SonosConnectionPanel
              getApiAccessToken={getApiAccessToken}
              open={connectionOpen || accessState === 'administrator'}
            />
          )}
          {accessState === 'authorized' && accounts[0] && (
            <SonosPlaybackPanel
              key={accounts[0].homeAccountId}
              accountId={accounts[0].homeAccountId}
              getApiAccessToken={getApiAccessToken}
              groupPickerTarget={groupPickerTarget}
              onOpenGroupPicker={openGroupPicker}
            />
          )}
        </>
      )}
    </main>
  )
}

export default App
