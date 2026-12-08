import type { Locator, Page } from '@playwright/test'

/**
 * What the video adds on top of the app: subtitles, a title card and a visible pointer (a recording by Playwright has
 * no mouse cursor). Only in the browser that records; the app knows nothing of it.
 */

/** Runs in every page before the app: a pointer that glides to where the mouse goes. */
export const pointerScript = () => {
  window.addEventListener('DOMContentLoaded', () => {
    const pointer = document.createElement('div')
    pointer.id = 'video-pointer'
    Object.assign(pointer.style, {
      position: 'fixed', top: '0', left: '0', width: '22px', height: '22px', marginLeft: '-11px', marginTop: '-11px',
      borderRadius: '50%', background: 'rgba(15, 118, 110, 0.35)', border: '2px solid rgba(15, 118, 110, 0.9)',
      pointerEvents: 'none', zIndex: '2147483647', transition: 'transform 450ms ease, opacity 200ms',
      transform: 'translate(640px, 360px)',
    })
    document.body.appendChild(pointer)
    window.addEventListener('mousemove', (event) => {
      pointer.style.transform = `translate(${event.clientX}px, ${event.clientY}px)`
    }, true)
    window.addEventListener('mousedown', () => (pointer.style.background = 'rgba(15, 118, 110, 0.75)'), true)
    window.addEventListener('mouseup', () => (pointer.style.background = 'rgba(15, 118, 110, 0.35)'), true)
  })
}

const pause = (page: Page, ms: number) => page.waitForTimeout(ms)

/** Reading time for a subtitle: about 15 characters a second, never under 2.5 s. */
const readingTime = (text: string) => Math.max(2500, text.length * 65)

/** A subtitle at the bottom, left on screen while the next actions happen; waits its reading time first. */
export async function say(page: Page, text: string, { wait = true }: { wait?: boolean } = {}) {
  await page.evaluate((caption) => {
    let bar = document.getElementById('video-caption')
    if (!bar) {
      bar = document.createElement('div')
      bar.id = 'video-caption'
      Object.assign(bar.style, {
        position: 'fixed', left: '50%', bottom: '28px', transform: 'translateX(-50%)', maxWidth: '1000px',
        padding: '12px 22px', borderRadius: '12px', background: 'rgba(17, 24, 39, 0.88)', color: 'white',
        font: '500 21px/1.4 system-ui, sans-serif', textAlign: 'center', pointerEvents: 'none',
        zIndex: '2147483646', boxShadow: '0 8px 24px rgba(0,0,0,0.25)', transition: 'opacity 250ms',
      })
      document.body.appendChild(bar)
    }
    bar.textContent = caption
    bar.style.opacity = caption ? '1' : '0'
  }, text)
  if (wait && text) await pause(page, readingTime(text))
}

/** A full-screen card (opening and closing). */
export async function card(page: Page, title: string, lines: string[], ms: number) {
  await page.evaluate(({ title, lines }) => {
    const overlay = document.createElement('div')
    overlay.id = 'video-card'
    Object.assign(overlay.style, {
      position: 'fixed', inset: '0', display: 'flex', flexDirection: 'column', alignItems: 'center',
      justifyContent: 'center', gap: '18px', background: 'linear-gradient(135deg, #0f766e, #134e4a)', color: 'white',
      font: '500 24px/1.5 system-ui, sans-serif', textAlign: 'center', zIndex: '2147483647', padding: '60px',
    })
    const heading = document.createElement('div')
    heading.textContent = title
    Object.assign(heading.style, { font: '700 52px/1.2 system-ui, sans-serif' })
    overlay.appendChild(heading)
    for (const line of lines) {
      const p = document.createElement('div')
      p.textContent = line
      overlay.appendChild(p)
    }
    document.body.appendChild(overlay)
  }, { title, lines })
  await pause(page, ms)
  await page.evaluate(() => document.getElementById('video-card')?.remove())
}

/** Types like a person, so the viewer sees the search happen. */
export async function typeSlowly(target: Locator, text: string) {
  await target.click()
  await target.pressSequentially(text, { delay: 110 })
}

export { pause }
