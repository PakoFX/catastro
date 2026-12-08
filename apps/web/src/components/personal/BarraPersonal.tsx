import { useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { LogOut, UserRound } from 'lucide-react'

import logo from '@/assets/logo-coatzacoalcos.webp'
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
    <header className="border-b-4 border-progress bg-table-header text-table-header-foreground">
      <div className="flex min-h-16 items-center gap-4 px-4 sm:px-6">
        <Link to="/personal" className="flex items-center gap-4">
          <img src={logo} alt="H. Ayuntamiento de Coatzacoalcos" className="h-9 w-auto" />
          <span className="hidden flex-col border-l border-table-header-foreground/40 pl-4 sm:flex">
            <span className="font-serif text-sh1 font-normal">Catastro Municipal</span>
            <span className="text-sd opacity-90">Backoffice</span>
          </span>
          <span className="sr-only">, ir a la bandeja</span>
        </Link>
        <div className="ml-auto flex items-center gap-3">
          <span className="flex size-9 items-center justify-center rounded-full bg-table-header-foreground/15" aria-hidden>
            <UserRound className="size-5" />
          </span>
          <span className="text-sd font-semibold">{NOMBRE_ROL[rol] ?? rol}</span>
          <button
            type="button"
            onClick={() => cerrar.mutate()}
            disabled={cerrar.isPending}
            className="flex size-10 items-center justify-center rounded-sm hover:bg-white/10 focus-visible:outline-2 focus-visible:outline-table-header-foreground"
            aria-label="Cerrar sesión"
          >
            <LogOut className="size-5" aria-hidden />
          </button>
        </div>
      </div>
    </header>
  )
}
