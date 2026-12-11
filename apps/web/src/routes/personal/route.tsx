import { Outlet, createFileRoute } from '@tanstack/react-router'

import { PaginaError } from '@/components/errores/PaginaError'
import { BotonAyuda } from '@/components/marco/BotonAyuda'
import { BarraPersonal } from '@/components/personal/BarraPersonal'
import { MenuPersonal } from '@/components/personal/MenuPersonal'
import { exigirPersonal } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/personal')({
  beforeLoad: ({ context, location }) => exigirPersonal(context.queryClient, location.href),
  component: Personal,
  // #648: una ruta del backoffice que no existe se ve dentro de su marco, con la barra y el menú.
  notFoundComponent: () => <PaginaError codigo="404" />,
})

function Personal() {
  const { sesion } = Route.useRouteContext()
  return (
    <div className="flex min-h-dvh flex-col bg-app-surface font-sans text-foreground dark:bg-muted/40">
      <a
        href="#contenido"
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:rounded-sm focus:bg-background focus:px-4 focus:py-2 focus:text-primary"
      >
        Saltar al contenido
      </a>
      <BarraPersonal rol={sesion.rol} />
      <div className="flex flex-1 flex-col md:flex-row">
        <MenuPersonal permisos={sesion.permisos} />
        {/* relative: las pantallas de mapa (visor) lo llenan con absolute inset-0. */}
        <main id="contenido" className="relative min-w-0 flex-1 px-4 py-8 sm:px-8">
          <Outlet />
        </main>
      </div>
      <footer className="bg-footer-surface px-4 py-2 text-center text-sd font-semibold text-white">
        <p>PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL</p>
      </footer>
      <BotonAyuda flotante />
    </div>
  )
}
