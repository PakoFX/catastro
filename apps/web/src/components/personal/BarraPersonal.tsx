import { useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'

import logoOscuro from '@/assets/logo-coatzacoalcos.webp'
import logo from '@/assets/logo-institucional-coatzacoalcos.png'
import { CuentaEncabezado } from '@/components/marco/CuentaEncabezado'
import { NotificacionesPersonal } from '@/components/personal/NotificacionesPersonal'
import { useCerrarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { NOMBRE_ROL } from '@/lib/sesion'

export function BarraPersonal({ rol, permisos }: { rol: string; permisos: string[] }) {
  const queryClient = useQueryClient()
  const navegar = useNavigate()
  const cerrar = useCerrarSesion({
    mutation: {
      onSettled: () => {
        queryClient.clear()
        navegar({ to: '/' })
      },
    },
  })

  return (
    <header className="bg-card text-brand-wine dark:text-card-foreground">
      <div className="flex min-h-16 flex-wrap items-center gap-x-4 gap-y-1 px-4 py-1 sm:px-6">
        <Link to="/personal" className="flex items-center gap-4 rounded-sm focus-visible:outline-2 focus-visible:outline-current">
          <img src={logo} alt="Gobierno de Coatzacoalcos" width={360} height={79} className="h-9 w-auto dark:hidden" />
          <img src={logoOscuro} alt="Gobierno de Coatzacoalcos" width={1536} height={312} className="hidden h-9 w-auto dark:block" />
          <span className="hidden flex-col border-l border-current/40 pl-4 sm:flex">
            <span className="font-serif text-sh1 font-normal">Catastro Municipal</span>
            <span className="text-sd opacity-90">Backoffice</span>
          </span>
          <span className="sr-only">, ir al inicio del personal</span>
        </Link>
        <div className="ml-auto flex min-w-0 flex-1 items-center justify-end gap-2 sm:flex-none sm:gap-3">
          {/* En teléfono no cabe junto a la campana y la cuenta (360 px). */}
          <Link to="/identidad" className="hidden min-h-12 items-center sm:inline-flex rounded-md px-2 font-semibold hover:underline focus-visible:outline-2">Mi identidad</Link>
          <NotificacionesPersonal permisos={permisos} />
          <CuentaEncabezado nombre={NOMBRE_ROL[rol] ?? rol} cerrando={cerrar.isPending} cerrar={() => cerrar.mutate()} />
        </div>
      </div>
      <div aria-hidden className="h-0.5 bg-brand-wine dark:bg-table-header" />
      <div aria-hidden className="h-0.5 bg-progress" />
    </header>
  )
}
