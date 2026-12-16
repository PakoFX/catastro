import { Outlet, createFileRoute, useMatches } from '@tanstack/react-router'

import { PaginaError } from '@/components/errores/PaginaError'
import { ControlesAsistencia } from '@/components/marco/ControlesAsistencia'
import { BarraPersonal } from '@/components/personal/BarraPersonal'
import { MenuPersonal } from '@/components/personal/MenuPersonal'
import { exigirPersonal } from '@/lib/sesion-guardia'

/**
 * Pantallas aparte: sin la barra ni el menú, el mapa ocupa toda la ventana. El editor de una orden y las propuestas que
 * se hacen sobre el mapa, incluida la manzana nueva (RF-VAL-01).
 */
const PANTALLA_COMPLETA = new Set<string>(['/personal/ordenes/$id', '/personal/valores_/$tipo', '/personal/valores_/manzana-nueva'])

export const Route = createFileRoute('/personal')({
  beforeLoad: ({ context, location }) => exigirPersonal(context.queryClient, location.href),
  component: Personal,
  // #648: una ruta del backoffice que no existe se ve dentro de su marco, con la barra y el menú.
  notFoundComponent: () => <PaginaError codigo="404" />,
})

function Personal() {
  const { sesion } = Route.useRouteContext()
  // Un id inválido (404) se queda dentro del marco, con la barra y el menú (#648).
  const completa = useMatches({ select: (ms) => ms.some((m) => PANTALLA_COMPLETA.has(m.routeId) && m.status === 'success') })
  if (completa)
    return (
      // Fija a la ventana: en escritorio la página no se desplaza; en teléfono, solo el contenido (mapa y luego el panel).
      <div className="fixed inset-0 flex flex-col bg-app-surface font-sans text-foreground dark:bg-muted/40">
        <main id="contenido" className="relative min-h-0 flex-1 overflow-y-auto overscroll-contain p-2 pb-24 sm:p-3 sm:pb-24 lg:overflow-hidden lg:pb-3">
          <Outlet />
        </main>
        <footer className="bg-footer-surface px-4 py-1 text-center text-xs font-semibold wrap-anywhere text-white sm:text-sd">
          <p>PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL</p>
        </footer>
        {/* Arriba del pie, que aquí siempre está a la vista. */}
        <ControlesAsistencia className="fixed right-4 bottom-14 z-20 sm:right-6 sm:bottom-12" />
      </div>
    )
  return (
    <div className="flex min-h-dvh flex-col bg-app-surface font-sans text-foreground dark:bg-muted/40">
      <a
        href="#contenido"
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:rounded-sm focus:bg-background focus:px-4 focus:py-2 focus:text-primary"
      >
        Saltar al contenido
      </a>
      <BarraPersonal rol={sesion.rol} permisos={sesion.permisos} />
      <div className="flex flex-1 flex-col lg:flex-row">
        <MenuPersonal permisos={sesion.permisos} />
        {/* El relleno inferior deja desplazar el final del contenido por encima de los dos botones flotantes. */}
        <main id="contenido" className="relative min-w-0 flex-1 px-4 pt-8 pb-20 sm:px-8">
          <Outlet />
        </main>
      </div>
      <footer className="bg-footer-surface px-20 py-3 text-center text-sd font-semibold wrap-anywhere text-white">
        <p>PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL</p>
      </footer>
      <ControlesAsistencia />
    </div>
  )
}
