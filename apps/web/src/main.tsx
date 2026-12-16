import '@fontsource-variable/noto-sans'
import './styles/theme.css'

import { MutationCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { RouterProvider, createRouter } from '@tanstack/react-router'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'

import { recordarPaginaAnterior } from './lib/pagina-anterior'
import { aplicarPreferencias, leerPreferencias } from './lib/preferencias'
import { pideSegundoFactorReciente } from './lib/segundo-factor'
import { routeTree } from './routeTree.gen'

// Antes de pintar, para que no parpadee el tema ni el tamaño de texto.
aplicarPreferencias(leerPreferencias())

const queryClient = new QueryClient({
  // RF-CTA-08: si una operación sensible pide confirmar otra vez el segundo factor, se va a confirmarlo
  // y se vuelve a la misma pantalla para repetirla.
  mutationCache: new MutationCache({
    onError: (e) => {
      if (!pideSegundoFactorReciente(e)) return
      void router.navigate({ to: '/segundo-factor', search: { volver: router.state.location.href, motivo: 'reciente' } })
    },
  }),
  defaultOptions: {
    // Errores 4xx no se reintentan: el servidor ya dio su respuesta.
    queries: { retry: (fallos, error) => fallos < 2 && !(error instanceof Error && 'status' in error && Number(error.status) < 500) },
  },
})

const router = createRouter({ routeTree, context: { queryClient }, defaultPreload: 'intent', scrollRestoration: true })
recordarPaginaAnterior(router)

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router
  }
}

const raiz = document.getElementById('raiz')
if (!raiz) throw new Error('falta #raiz en index.html')

createRoot(raiz).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  </StrictMode>,
)
