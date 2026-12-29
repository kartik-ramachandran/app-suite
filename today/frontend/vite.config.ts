import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// strictPort: if 5305 is taken, FAIL — a silent fallback port means you test one
// server while the browser refreshes another.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5305,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5355',
        changeOrigin: true
      }
    }
  }
})
