/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The API runs on http://localhost:5144 (dotnet run --project src/RentCar.Api). In development the browser only talks to
// Vite (http://localhost:5173), which forwards /api and the SignalR hub - no CORS needed; the backend's CORS list still
// contains the Vite origin for a frontend served on its own (VITE_API_URL).
const apiTarget = process.env.API_URL ?? 'http://localhost:5144'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    // the browser checks write screenshots under e2e/out; nothing there (or in the OpenAPI snapshot) is part of the app
    watch: { ignored: ['**/e2e/**', '**/openapi/**', '**/dist/**'] },
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true },
      '/hubs': { target: apiTarget, changeOrigin: true, ws: true },
      '/health': { target: apiTarget, changeOrigin: true },
      '/scalar': { target: apiTarget, changeOrigin: true },
      '/openapi': { target: apiTarget, changeOrigin: true },
    },
  },
  build: {
    chunkSizeWarningLimit: 600, // Mantine (all components, ~150 kB gzip) is one cached chunk
    // Libraries in their own long-cached chunks; the pages are split by route (lazy routes in router.tsx).
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            { name: 'react', test: /node_modules[\\/](react|react-dom|react-router|scheduler)[\\/]/ },
            { name: 'mantine', test: /node_modules[\\/](@mantine|@floating-ui)[\\/]/ },
            { name: 'signalr', test: /node_modules[\\/]@microsoft[\\/]signalr/ },
            // Recharts (+ d3, redux) only for the staff dashboards, loaded with them
            { name: 'charts', test: /node_modules[\\/](recharts|d3-[a-z-]+|victory-vendor|internmap|decimal\.js-light|es-toolkit|immer|reselect|@reduxjs|redux|react-redux|use-sync-external-store)[\\/]/ },
            { name: 'vendor', test: /node_modules/ },
          ],
        },
      },
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
})
