import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import SonosConnectionPanel from './SonosConnectionPanel'

const jsonResponse = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })

describe('SonosConnectionPanel', () => {
  const getApiAccessToken = vi.fn().mockResolvedValue('test-access-token')

  beforeEach(() => {
    vi.clearAllMocks()
    window.history.replaceState(null, '', '/')
    vi.stubGlobal('fetch', vi.fn())
  })

  it('lets an administrator start a Sonos authorization flow', async () => {
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/access/administrator') return jsonResponse({ allowed: true })
      if (path === '/api/sonos/connection') {
        return jsonResponse({ status: 'notConnected', householdId: null })
      }
      if (path === '/api/sonos/authorization/start' && init?.method === 'POST') {
        return jsonResponse({ authorizationUrl: 'https://sonos.example/authorize' })
      }

      throw new Error(`Unexpected request: ${path}`)
    })
    const navigate = vi.fn()

    render(<SonosConnectionPanel getApiAccessToken={getApiAccessToken} navigate={navigate} />)

    await fireEvent.click(await screen.findByRole('button', { name: 'Connect Sonos' }))

    await waitFor(() => expect(navigate).toHaveBeenCalledWith('https://sonos.example/authorize'))
    const startRequest = vi.mocked(fetch).mock.calls.find(([input]) =>
      String(input) === '/api/sonos/authorization/start')
    expect(startRequest?.[1]).toMatchObject({ method: 'POST', credentials: 'same-origin' })
    expect(new Headers(startRequest?.[1]?.headers).get('Authorization')).toBe('Bearer test-access-token')
  })

  it('completes household selection after the Sonos callback', async () => {
    window.history.replaceState(null, '', '/?sonosAuthorization=complete')
    let connected = false
    let submittedHousehold = ''
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/api/access/administrator') return jsonResponse({ allowed: true })
      if (path === '/api/sonos/connection') {
        return jsonResponse(connected
          ? { status: 'connected', householdId: 'office-household' }
          : { status: 'notConnected', householdId: null })
      }
      if (path === '/api/sonos/authorization/households' && !init?.method) {
        return jsonResponse({
          status: 'selectionRequired',
          householdId: null,
          households: ['personal-household', 'office-household'],
        })
      }
      if (path === '/api/sonos/authorization/households' && init?.method === 'POST') {
        submittedHousehold = (JSON.parse(String(init.body)) as { householdId: string }).householdId
        connected = true
        return jsonResponse({ status: 'connected', householdId: 'office-household', households: [] })
      }

      throw new Error(`Unexpected request: ${path}`)
    })

    render(<SonosConnectionPanel getApiAccessToken={getApiAccessToken} open={false} />)

    expect(await screen.findByText('Choose the household used by the office before completing the connection.'))
      .toBeVisible()
    fireEvent.change(screen.getByLabelText('Office household'), {
      target: { value: 'office-household' },
    })
    await fireEvent.click(screen.getByRole('button', { name: 'Connect selected household' }))

    await waitFor(() => expect(submittedHousehold).toBe('office-household'))
    expect(await screen.findByText('office-household')).toBeInTheDocument()
    expect(screen.getByText('The office Sonos connection is ready.')).toBeInTheDocument()
  })

  it('does not expose connection administration to a non-administrator', async () => {
    vi.mocked(fetch).mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/api/access/administrator') return jsonResponse({ title: 'Forbidden' }, 403)
      if (path === '/api/sonos/connection') {
        return jsonResponse({ status: 'connected', householdId: 'office-household' })
      }

      throw new Error(`Unexpected request: ${path}`)
    })

    render(<SonosConnectionPanel getApiAccessToken={getApiAccessToken} />)

    expect(await screen.findByText('office-household')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /connect sonos/i })).not.toBeInTheDocument()
    expect(fetch).not.toHaveBeenCalledWith(
      '/api/sonos/authorization/start',
      expect.anything(),
    )
  })

  it('shows recovery guidance while the connection panel is closed', async () => {
    vi.mocked(fetch).mockImplementation(async (input) => {
      if (String(input) === '/api/access/administrator') return jsonResponse({}, 403)
      return jsonResponse({ status: 'reauthorizationRequired', householdId: null })
    })

    render(<SonosConnectionPanel getApiAccessToken={getApiAccessToken} open={false} />)

    expect(await screen.findByText('Ask an administrator to reconnect the office Sonos account.')).toBeVisible()
  })
})
