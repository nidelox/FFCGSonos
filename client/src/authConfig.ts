import { BrowserCacheLocation, PublicClientApplication } from '@azure/msal-browser'

const tenantId = import.meta.env.VITE_ENTRA_TENANT_ID.trim()
const clientId = import.meta.env.VITE_ENTRA_CLIENT_ID.trim()
const apiScope = import.meta.env.VITE_ENTRA_API_SCOPE.trim()

export const isIdentityConfigurationComplete = Boolean(tenantId && clientId && apiScope)
export const apiScopes = apiScope ? [apiScope] : []

export const msalInstance = new PublicClientApplication({
  auth: {
    clientId: clientId || '00000000-0000-0000-0000-000000000000',
    authority: `https://login.microsoftonline.com/${tenantId || 'organizations'}`,
    redirectUri: window.location.origin,
  },
  cache: {
    cacheLocation: BrowserCacheLocation.SessionStorage,
  },
})
