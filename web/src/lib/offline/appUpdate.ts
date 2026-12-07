import { registerSW } from 'virtual:pwa-register'

/**
 * Registers the service worker and decides WHEN a new version of the app takes over (ADR 0021).
 *
 * The plugin's default reloads the page as soon as a new version activates: in the POS that could be in the middle
 * of a sale. Instead:
 * - first install (the page started without a service worker): the code running is already the newest, nothing to do;
 * - a new version: it is applied on the next move between screens (a full load of the screen the user is going to),
 *   never in the middle of what they are doing.
 */
let updateReady = false

export function registerAppServiceWorker() {
  if (!('serviceWorker' in navigator)) return
  const startedControlled = navigator.serviceWorker.controller !== null

  registerSW({
    immediate: true,
    onNeedReload: () => {
      if (startedControlled) updateReady = true
    },
  })
}

/** Called on every route change: true when it did a full load to start the new version. */
export function applyUpdateOnNavigation(): boolean {
  if (!updateReady) return false
  updateReady = false
  window.location.reload()
  return true
}
