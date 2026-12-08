import { defineConfig } from '@playwright/test'

/**
 * The demo video (npm run video): a guided tour of the public demo, recorded by Playwright on the app running as in
 * production with the demo on (DEMO_ENABLED=true docker compose --profile app up -d --build). Regenerated whenever the
 * app changes, instead of re-recording by hand. Not part of the e2e tests.
 */
export default defineConfig({
  testDir: './video',
  workers: 1,
  reporter: 'list',
  timeout: 10 * 60_000,
  // A broken step fails at once instead of waiting for the whole test's timeout.
  expect: { timeout: 15_000 },
  use: {
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:8080',
    channel: process.env.CI ? undefined : 'msedge',
    locale: 'es-CO',
    timezoneId: 'America/Bogota',
    colorScheme: 'light',
  },
})
