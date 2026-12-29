import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// strictPort: if 5308 is taken, FAIL — a silent fallback port means you test one
// server while the browser refreshes another.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5308,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5358',
        changeOrigin: true
      }
    }
  }
})
