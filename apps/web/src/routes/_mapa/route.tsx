import { Outlet, createFileRoute } from '@tanstack/react-router'

import { MarcoMapa } from '@/components/marco/MarcoMapa'

/** Pantallas públicas con el mapa a pantalla completa (la URL no cambia: el grupo no tiene segmento). */
export const Route = createFileRoute('/_mapa')({
  component: () => (
    <MarcoMapa>
      <Outlet />
    </MarcoMapa>
  ),
})
