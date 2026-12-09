import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { MsalProvider } from '@azure/msal-react'
import App from './App'
import { msalInstance } from './authConfig'
import './index.css'

const rootElement = document.getElementById('root')
if (!rootElement) {
  throw new Error('The application root element was not found.')
}

const root = createRoot(rootElement)

void msalInstance.initialize().then(() => {
  root.render(
    <StrictMode>
      <MsalProvider instance={msalInstance}>
        <App />
      </MsalProvider>
    </StrictMode>,
  )
}).catch((error: unknown) => {
  console.error('Microsoft sign-in initialization failed.', error)
  root.render(
    <main className="app-shell">
      <section className="status-card" role="alert">
        <h1>Sign-in is unavailable</h1>
        <p>Check the Entra configuration and reload the application.</p>
      </section>
    </main>,
  )
})
