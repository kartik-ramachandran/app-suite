import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The App Launcher reads `port:` below to know where these screens live, and
// starts the PDF service (backend/PdfAI.API) on 5352. /api goes to it, so the
// page and the service share one origin and need no CORS.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5302,
    strictPort: true,
    proxy: { '/api': { target: 'http://localhost:5352', changeOrigin: true } },
  },
})
