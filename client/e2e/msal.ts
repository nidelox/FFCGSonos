import type { ReactNode } from 'react'
import { InteractionStatus } from '@azure/msal-browser'

const accounts = [{
  homeAccountId: sessionStorage.getItem('e2e-account') ?? 'test-account',
  username: 'test@example.invalid',
}]
const instance = {
  acquireTokenSilent: async () => ({ accessToken: 'e2e-test-token' }),
  acquireTokenRedirect: async () => {},
  loginRedirect: async () => {},
  logoutRedirect: async () => { sessionStorage.setItem('e2e-signout', 'true') },
}

export function MsalProvider({ children }: { children: ReactNode }): ReactNode {
  return children
}

export function useIsAuthenticated() {
  return true
}

export function useMsal() {
  return { accounts, inProgress: InteractionStatus.None, instance }
}
