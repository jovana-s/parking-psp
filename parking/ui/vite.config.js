import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// Development: /api is proxied to the Parking API (without the /api prefix), the same way nginx does it in Docker.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 3101,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5101',
        changeOrigin: true,
        rewrite: (path) => path.replace(/^\/api/, ''),
      },
    },
  },
})
