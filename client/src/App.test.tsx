import { InteractionStatus, PublicClientApplication, type AccountInfo } from '@azure/msal-browser'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { useIsAuthenticated, useMsal } from '@azure/msal-react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'

vi.mock('@azure/msal-react', () => ({
  useIsAuthenticated: vi.fn(),
  useMsal: vi.fn(),
}))

vi.mock('./authConfig', () => ({
  apiScopes: ['api://office-sonos/access_as_user'],
  isIdentityConfigurationComplete: true,
}))

const account: AccountInfo = {
  homeAccountId: 'employee',
  localAccountId: 'employee',
  environment: 'login.microsoftonline.com',
  tenantId: 'test-tenant',
  username: 'employee@example.com',
  name: 'Test Employee',
}

const msalInstance = new PublicClientApplication({
  auth: { clientId: '00000000-0000-0000-0000-000000000001' },
})
const logger = msalInstance.getLogger()

const loginRedirect = vi.spyOn(msalInstance, 'loginRedirect')
const acquireTokenSilent = vi.spyOn(msalInstance, 'acquireTokenSilent')
const logoutRedirect = vi.spyOn(msalInstance, 'logoutRedirect')

describe('App', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    localStorage.clear()
    vi.mocked(useIsAuthenticated).mockReturnValue(false)
    vi.mocked(useMsal).mockReturnValue({
      accounts: [],
      inProgress: InteractionStatus.None,
      instance: msalInstance,
      logger,
    })
    vi.stubGlobal('fetch', vi.fn())
  })

  it('prompts a signed-out visitor to sign in', async () => {
    render(<App />)

    await fireEvent.click(screen.getByRole('button', { name: 'Sign in with Microsoft' }))

    expect(loginRedirect).toHaveBeenCalledOnce()
    expect(screen.getByRole('heading', { name: 'Sign in to continue' })).toBeInTheDocument()
  })

  it('acquires an API token and shows controller access when authorized', async () => {
    vi.mocked(useIsAuthenticated).mockReturnValue(true)
    vi.mocked(useMsal).mockReturnValue({
      accounts: [account],
      inProgress: InteractionStatus.None,
      instance: msalInstance,
      logger,
    })
    acquireTokenSilent.mockResolvedValue({
      accessToken: 'test-access-token',
      account,
      authority: 'https://login.microsoftonline.com/test-tenant',
      uniqueId: 'employee',
      tenantId: 'test-tenant',
      scopes: ['api://office-sonos/access_as_user'],
      idToken: '',
      idTokenClaims: {},
      fromCache: true,
      expiresOn: new Date(Date.now() + 60_000),
      extExpiresOn: new Date(Date.now() + 60_000),
      tokenType: 'Bearer',
      correlationId: 'test',
      cloudGraphHostName: '',
      msGraphHost: '',
    })
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/access/controller') {
        return new Response(null, { status: 200 })
      }

      if (String(input) === '/api/access/administrator') {
        return new Response(null, { status: 403 })
      }

      if (String(input) === '/api/sonos/groups') {
        return new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } })
      }

      return new Response(
        JSON.stringify({ status: 'connected', householdId: 'office-household' }),
        { status: 200, headers: { 'Content-Type': 'application/json' } },
      )
    })

    render(<App />)

    expect(await screen.findByRole('heading', { name: 'Playback controls' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Controller access granted' })).not.toBeInTheDocument()
    const menu = screen.getByRole('button', { name: 'Menu' })
    expect(menu.textContent).toBe('')
    expect(menu.querySelector('svg')).toHaveAttribute('aria-hidden', 'true')
    fireEvent.click(menu)
    fireEvent.click(screen.getByRole('button', { name: 'Sonos connection' }))
    expect(await screen.findByRole('heading', { name: 'Office Sonos connection' })).toBeVisible()
    expect(acquireTokenSilent).toHaveBeenCalled()
    expect(fetch).toHaveBeenCalledWith(
      '/api/access/controller',
      expect.objectContaining({
        headers: { Authorization: 'Bearer test-access-token' },
      }),
    )
  })

  it('shows an access-denied state when the API rejects the user role', async () => {
    vi.mocked(useIsAuthenticated).mockReturnValue(true)
    vi.mocked(useMsal).mockReturnValue({
      accounts: [account],
      inProgress: InteractionStatus.None,
      instance: msalInstance,
      logger,
    })
    acquireTokenSilent.mockResolvedValue({
      accessToken: 'test-access-token',
      account,
      authority: 'https://login.microsoftonline.com/test-tenant',
      uniqueId: 'employee',
      tenantId: 'test-tenant',
      scopes: ['api://office-sonos/access_as_user'],
      idToken: '',
      idTokenClaims: {},
      fromCache: true,
      expiresOn: new Date(Date.now() + 60_000),
      extExpiresOn: new Date(Date.now() + 60_000),
      tokenType: 'Bearer',
      correlationId: 'test',
      cloudGraphHostName: '',
      msGraphHost: '',
    })
    vi.mocked(fetch).mockResolvedValue(new Response(null, { status: 403 }))

    render(<App />)

    expect(await screen.findByRole('heading', { name: 'Access denied' })).toBeInTheDocument()
    expect(screen.getByText(/not assigned the Sonos controller role/)).toBeInTheDocument()
    expect(logoutRedirect).not.toHaveBeenCalled()
  })

  it('lets an administrator manage the connection without the controller role', async () => {
    vi.mocked(useIsAuthenticated).mockReturnValue(true)
    vi.mocked(useMsal).mockReturnValue({
      accounts: [account],
      inProgress: InteractionStatus.None,
      instance: msalInstance,
      logger,
    })
    acquireTokenSilent.mockResolvedValue({
      accessToken: 'test-access-token',
      account,
      authority: 'https://login.microsoftonline.com/test-tenant',
      uniqueId: 'employee',
      tenantId: 'test-tenant',
      scopes: ['api://office-sonos/access_as_user'],
      idToken: '',
      idTokenClaims: {},
      fromCache: true,
      expiresOn: new Date(Date.now() + 60_000),
      extExpiresOn: new Date(Date.now() + 60_000),
      tokenType: 'Bearer',
      correlationId: 'test',
      cloudGraphHostName: '',
      msGraphHost: '',
    })
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/access/controller') {
        return new Response(null, { status: 403 })
      }

      if (String(input) === '/api/access/administrator') {
        return new Response(null, { status: 200 })
      }

      return new Response(
        JSON.stringify({ status: 'notConnected', householdId: null }),
        { status: 200, headers: { 'Content-Type': 'application/json' } },
      )
    })

    render(<App />)

    expect(await screen.findByRole('button', { name: 'Connect Sonos' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Speaker group')).not.toBeInTheDocument()
  })

  it('provides sign-out from the menu for an authenticated user', async () => {
    vi.mocked(useIsAuthenticated).mockReturnValue(true)
    vi.mocked(useMsal).mockReturnValue({
      accounts: [account],
      inProgress: InteractionStatus.None,
      instance: msalInstance,
      logger,
    })
    acquireTokenSilent.mockResolvedValue({
      accessToken: 'test-access-token',
      account,
      authority: 'https://login.microsoftonline.com/test-tenant',
      uniqueId: 'employee',
      tenantId: 'test-tenant',
      scopes: ['api://office-sonos/access_as_user'],
      idToken: '',
      idTokenClaims: {},
      fromCache: true,
      expiresOn: new Date(Date.now() + 60_000),
      extExpiresOn: new Date(Date.now() + 60_000),
      tokenType: 'Bearer',
      correlationId: 'test',
      cloudGraphHostName: '',
      msGraphHost: '',
    })
    vi.mocked(fetch).mockResolvedValue(new Response(null, { status: 403 }))

    render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Menu' }))
    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }))

    expect(logoutRedirect).toHaveBeenCalledOnce()
  })

  it('switches saved group selections when the signed-in account changes', async () => {
    const otherAccount = { ...account, homeAccountId: 'other-employee' }
    localStorage.setItem('sonos.selectedGroup.employee', 'one')
    localStorage.setItem('sonos.selectedGroup.other-employee', 'two')
    vi.mocked(useIsAuthenticated).mockReturnValue(true)
    vi.mocked(useMsal).mockReturnValue({
      accounts: [account], inProgress: InteractionStatus.None, instance: msalInstance, logger,
    })
    acquireTokenSilent.mockResolvedValue({
      accessToken: 'test-access-token', account, authority: '', uniqueId: '', tenantId: '',
      scopes: [], idToken: '', idTokenClaims: {}, fromCache: true, expiresOn: null,
      extExpiresOn: new Date(), tokenType: 'Bearer', correlationId: '', cloudGraphHostName: '', msGraphHost: '',
    })
    vi.mocked(fetch).mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/api/access/controller') return new Response(null, { status: 200 })
      if (path === '/api/access/administrator') return new Response(null, { status: 403 })
      const body = path === '/api/sonos/groups'
        ? [{ id: 'one', name: 'One', playerIds: [] }, { id: 'two', name: 'Two', playerIds: [] }]
        : path === '/api/sonos/connection'
          ? { status: 'connected', householdId: 'office' }
          : { groupId: 'one', playbackState: 'PAUSED', volume: 20, muted: false, volumeFixed: false }
      return new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } })
    })

    const { rerender } = render(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Menu' }))
    await waitFor(() => expect(screen.getByLabelText('Speaker group')).toHaveValue('one'))
    fireEvent.click(screen.getByRole('button', { name: 'Menu' }))
    expect(screen.getByText('Speaker group: One')).toBeVisible()
    vi.mocked(useMsal).mockReturnValue({
      accounts: [otherAccount], inProgress: InteractionStatus.None, instance: msalInstance, logger,
    })
    rerender(<App />)
    fireEvent.click(screen.getByRole('button', { name: 'Menu' }))
    await waitFor(() => expect(screen.getByLabelText('Speaker group')).toHaveValue('two'))
    fireEvent.click(screen.getByRole('button', { name: 'Menu' }))
    expect(screen.getByText('Speaker group: Two')).toBeVisible()
  })
})
