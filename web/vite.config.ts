/// <reference types="vitest/config" />
import { fileURLToPath, URL } from 'node:url'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import { VitePWA } from 'vite-plugin-pwa'

// The API runs on 5228 (dotnet run, "http" profile). The dev server proxies /api to it, so the browser sees
// a single origin: the SameSite=Strict refresh cookie works and no CORS configuration is needed.
const apiUrl = 'http://localhost:5228'

// https://vite.dev/config/
export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    // An installable app whose files work without internet (ADR 0021). The data the POS needs offline lives in
    // IndexedDB (src/lib/offline), not in the service worker's cache: the API is never cached here.
    VitePWA({
      registerType: 'autoUpdate',
      injectRegister: false, // registered in main.tsx (no inline script: the CSP forbids it)
      manifest: {
        name: 'Farmacia',
        short_name: 'Farmacia',
        description: 'Punto de venta e inventario de la farmacia',
        lang: 'es-CO',
        start_url: '/vender',
        display: 'standalone',
        background_color: '#ffffff',
        theme_color: '#0f766e',
        icons: [{ src: '/favicon.svg', sizes: 'any', type: 'image/svg+xml', purpose: 'any' }],
      },
      workbox: {
        // Take control of the page that installed it, not only of the next one: a cashier who opens the app once and
        // loses the internet before reloading must still be able to reload it.
        clientsClaim: true,
        skipWaiting: true,
        globPatterns: ['**/*.{js,css,html,svg,woff2}'],
        // Any app route opens the app; the API, the hub and the health check are never answered from the cache.
        navigateFallback: '/index.html',
        navigateFallbackDenylist: [/^\/api/, /^\/hubs/, /^\/health/, /^\/openapi/, /^\/scalar/],
      },
    }),
  ],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    proxy: {
      '/api': apiUrl,
      '/health': apiUrl,
      // The real-time hub: WebSockets too.
      '/hubs': { target: apiUrl, ws: true },
    },
  },
  test: {
    // Same time zone on every machine (CI runs in UTC): date tests must fail if code mixes up local and UTC.
    env: { TZ: 'America/Bogota' },
  },
})
