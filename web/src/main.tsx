import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import { registerAppServiceWorker } from './lib/offline/appUpdate'
import { requestPersistentStorage } from './lib/offline/db'

// The service worker keeps the app's files, so a reload without internet still opens the app (ADR 0021). Only in
// production builds: the plugin does not register it in development. See appUpdate.ts for when a new version applies.
registerAppServiceWorker()
void requestPersistentStorage().catch(() => false)

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
