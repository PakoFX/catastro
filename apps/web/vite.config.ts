import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import { tanstackRouter } from '@tanstack/router-plugin/vite'
import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv } from 'vite'
import { LLAVES_PUBLICAS_OPENPAY, llavesPublicasOpenpay } from './src/lib/llaves-openpay'

export default defineConfig(({ mode }) => {
  // Llaves PÚBLICAS de Openpay del `.env` de la raíz → `VITE_OPENPAY_*` (solo esas dos; la privada no se lee).
  // Vite las recoge de process.env al cargar el entorno, después de evaluar esta configuración.
  const raiz = loadEnv(mode, path.resolve(import.meta.dirname, '../..'), Object.keys(LLAVES_PUBLICAS_OPENPAY))
  const web = { ...loadEnv(mode, import.meta.dirname, 'VITE_OPENPAY_'), ...process.env }
  Object.assign(process.env, llavesPublicasOpenpay(raiz, web))
  return {
    // El plugin del router va antes que react(): genera src/routeTree.gen.ts.
    plugins: [tanstackRouter({ target: 'react', autoCodeSplitting: true }), react(), tailwindcss()],
    resolve: { alias: { '@': path.resolve(import.meta.dirname, 'src') }, dedupe: ['react', 'react-dom'] },
    // Las rutas se cargan en trozos: sin esto, Vite descubre el mapa al abrir la pantalla y recarga la página.
    optimizeDeps: { include: ['maplibre-gl', 'terra-draw', 'terra-draw-maplibre-gl-adapter', 'zxing-wasm/reader', 'tesseract.js'] },
    server: {
      port: 5173,
      // Mismo origen que la API: la cookie de sesión (SameSite=Strict) viaja sola.
      // Las e2e mandan PROXY_API y PROXY_MARTIN a un puerto cerrado (playwright.config.ts): lo que una prueba no
      // simula falla igual que en el CI, sin importar qué corra en el 8080 o el 3001 de cada máquina.
      proxy: {
        '/api': process.env.PROXY_API ?? 'http://localhost:8080',
        // Martin (make mapa): capas públicas de contexto, sin datos de personas.
        '/martin': { target: process.env.PROXY_MARTIN ?? 'http://localhost:3001', rewrite: (ruta) => ruta.replace(/^\/martin/, '') },
      },
    },
  }
})
