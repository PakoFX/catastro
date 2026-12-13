import { Outlet, createFileRoute } from '@tanstack/react-router'

import { MarcoMapa } from '@/components/marco/MarcoMapa'
import { exigirIdentidadEntregada } from '@/lib/identidad-guardia'

/** Pantallas públicas con el mapa a pantalla completa (la URL no cambia: el grupo no tiene segmento). */
export const Route = createFileRoute('/_mapa')({
  // #958: sin entregar la INE, Mis predios regresa a «Mi identidad».
  beforeLoad: ({ context, location }) => exigirIdentidadEntregada(context.queryClient, location.pathname),
  component: () => (
    <MarcoMapa>
      <Outlet />
    </MarcoMapa>
  ),
})
