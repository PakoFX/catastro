import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import { tanstackRouter } from '@tanstack/router-plugin/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  // El plugin del router va antes que react(): genera src/routeTree.gen.ts.
  plugins: [tanstackRouter({ target: 'react', autoCodeSplitting: true }), react(), tailwindcss()],
  resolve: { alias: { '@': path.resolve(import.meta.dirname, 'src') }, dedupe: ['react', 'react-dom'] },
  // Las rutas se cargan en trozos: sin esto, Vite descubre el mapa al abrir la pantalla y recarga la página.
  optimizeDeps: { include: ['maplibre-gl', 'terra-draw', 'terra-draw-maplibre-gl-adapter'] },
  server: {
    port: 5173,
    // Mismo origen que la API: la cookie de sesión (SameSite=Strict) viaja sola.
    proxy: {
      '/api': 'http://localhost:8080',
      // Martin (make mapa): capas públicas de contexto, sin datos de personas.
      '/martin': { target: 'http://localhost:3001', rewrite: (ruta) => ruta.replace(/^\/martin/, '') },
    },
  },
})
