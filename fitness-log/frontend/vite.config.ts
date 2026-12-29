import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// strictPort: if 5316 is taken, FAIL — a silent fallback port means you test one
// server while the browser refreshes another.
export default defineConfig({
  plugins: [react()],
  build: {
    // The icon set (every weight of ~200 icons) is one large, cacheable file; the app itself is small.
    chunkSizeWarningLimit: 1000,
    rollupOptions: {
      output: {
        // The icon set and React in their own files, cached across releases.
        manualChunks: id => id.includes('@phosphor-icons') ? 'icons' : id.includes('node_modules') ? 'vendor' : undefined,
      },
    },
  },
  server: {
    port: 5316,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5366',
        changeOrigin: true
      }
    }
  }
})
