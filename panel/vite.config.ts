import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Sunucu paneli :8080 yerine geliştirmede :8088'de çalışır
const backend = 'http://localhost:8088'

const proxy = {
  '/api': { target: backend, changeOrigin: true },
  '/hubs': { target: backend, changeOrigin: true, ws: true },
}

// https://vite.dev/config/
export default defineConfig({
  base: '/',
  plugins: [react()],
  server: { proxy },
  preview: { proxy },
  build: { outDir: 'dist', chunkSizeWarningLimit: 1000 },
})
