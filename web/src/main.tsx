import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { registerSW } from 'virtual:pwa-register'
import './index.css'
import App from './App.tsx'
import { requestPersistentStorage } from './lib/offline/db'

// The service worker keeps the app's files, so a reload without internet still opens the app (ADR 0021). Only in
// production builds: the plugin does not register it in development. A new version is used from the next load.
registerSW({ immediate: true })
void requestPersistentStorage().catch(() => false)

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
