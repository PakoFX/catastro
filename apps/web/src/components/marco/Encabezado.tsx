import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'

import logo from '@/assets/logo-coatzacoalcos.webp'
import { useCerrarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { consultaSesion, esPersonal } from '@/lib/sesion'

import { BarraAccesibilidad } from './BarraAccesibilidad'

const enlace = 'rounded-md px-3 py-2 text-sd font-semibold text-ink transition-colors hover:bg-secondary hover:text-brand-wine focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary [&.active]:bg-secondary [&.active]:text-brand-wine'
const destacado = 'rounded-lg bg-brand-wine px-5 py-2.5 text-cta text-primary-foreground transition-[background-color,transform] hover:-translate-y-0.5 hover:bg-brand-wine/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary'

export function Encabezado() {
  const { data } = useQuery(consultaSesion())
  const sesion = data?.data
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
    <header className="relative z-10 bg-white text-ink dark:bg-white dark:text-ink">
      <BarraAccesibilidad />
      <div className="bg-white dark:bg-white">
        <div className="mx-auto flex min-h-20 w-full max-w-[1800px] flex-wrap items-center gap-x-6 gap-y-3 px-5 py-3 sm:px-8 lg:px-12 2xl:px-16">
          <Link to="/" className="flex items-center gap-4 rounded-md focus-visible:outline-2 focus-visible:outline-primary" aria-label="Catastro Municipal, inicio">
            <span className="rounded-lg bg-brand-wine px-3 py-2"><img src={logo} alt="H. Ayuntamiento de Coatzacoalcos" className="h-10 w-auto" /></span>
            <span className="hidden flex-col border-l border-border pl-4 md:flex">
              <span className="font-serif text-sh1 font-normal">Catastro Municipal</span>
              <span className="text-sd text-ink/70">Coatzacoalcos, Veracruz</span>
            </span>
          </Link>
          <nav aria-label="Principal" className="ml-auto flex flex-wrap items-center gap-1">
            <Link to="/" className={enlace} activeProps={{ className: 'active' }} activeOptions={{ exact: true }}>Trámites</Link>
            <Link to="/verificar" className={enlace} activeProps={{ className: 'active' }}>Verificar documento</Link>
            <Link to="/ayuda" className={enlace} activeProps={{ className: 'active' }}>Ayuda</Link>
            {sesion && esPersonal(sesion.rol) ? (
              <Link to="/personal" className={destacado}>Ir al backoffice</Link>
            ) : sesion ? (
              <>
                <Link to="/mis-predios" search={{}} className={enlace} activeProps={{ className: 'active' }}>Mis predios</Link>
                <Link to="/mis-tramites" search={{ pagina: 1 }} className={enlace} activeProps={{ className: 'active' }}>Mis trámites</Link>
                <Link to="/recibos" search={{ pagina: 1 }} className={enlace} activeProps={{ className: 'active' }}>Recibos</Link>
                <button type="button" className={destacado} onClick={() => cerrar.mutate()} disabled={cerrar.isPending}>Cerrar sesión</button>
              </>
            ) : <Link to="/ingreso" className={destacado}>Iniciar sesión</Link>}
          </nav>
        </div>
      </div>
      <div aria-hidden className="h-0.5 bg-brand-wine" />
      <div aria-hidden className="h-0.5 bg-progress" />
    </header>
  )
}
