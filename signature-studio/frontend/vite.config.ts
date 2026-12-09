import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Atrium reads `port:` below to know where these screens live, and starts the
// API (backend/SignatureStudio.Api) on 5354. /api goes to it, same origin.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5304,
    strictPort: true,
    proxy: { '/api': { target: 'http://localhost:5354', changeOrigin: true } },
  },
})
