import { useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { LogOut, UserRound } from 'lucide-react'

import logoOscuro from '@/assets/logo-coatzacoalcos.webp'
import logo from '@/assets/logo-institucional-coatzacoalcos.png'
import { BarraAccesibilidad } from '@/components/marco/BarraAccesibilidad'
import { BotonAyuda } from '@/components/marco/BotonAyuda'
import { useCerrarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { NOMBRE_ROL } from '@/lib/sesion'

export function BarraPersonal({ rol }: { rol: string }) {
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
      <BarraAccesibilidad />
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
        <div className="ml-auto flex items-center gap-3">
          <span className="hidden size-9 items-center justify-center rounded-full bg-current/10 sm:flex" aria-hidden>
            <UserRound className="size-5" />
          </span>
          <span className="text-sd font-semibold">{NOMBRE_ROL[rol] ?? rol}</span>
          <BotonAyuda compacto />
          <button
            type="button"
            onClick={() => cerrar.mutate()}
            disabled={cerrar.isPending}
            className="flex size-10 items-center justify-center rounded-sm hover:bg-current/10 focus-visible:outline-2 focus-visible:outline-current"
            aria-label="Cerrar sesión"
          >
            <LogOut className="size-5" aria-hidden />
          </button>
        </div>
      </div>
      <div aria-hidden className="h-0.5 bg-brand-wine dark:bg-table-header" />
      <div aria-hidden className="h-0.5 bg-progress" />
    </header>
  )
}
