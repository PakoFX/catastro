import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: { alias: { '@': path.resolve(import.meta.dirname, 'src') } },
  server: {
    port: 5173,
    // Mismo origen que la API: la cookie de sesión (SameSite=Strict) viaja sola.
    proxy: { '/api': 'http://localhost:8080' },
  },
})
