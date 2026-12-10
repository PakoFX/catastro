import { useQuery } from '@tanstack/react-query'
import { Link, useMatch, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'

import logo from '@/assets/logo-institucional-coatzacoalcos.png'
import logoOscuro from '@/assets/logo-coatzacoalcos.webp'
import { interpretarError } from '@/lib/api/cliente'
import { useCerrarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { consultaSesion, esPersonal } from '@/lib/sesion'

import { BarraAccesibilidad } from './BarraAccesibilidad'
import { CuentaEncabezado } from './CuentaEncabezado'

const enlace = 'rounded-md px-2.5 py-1.5 text-sd font-semibold text-ink transition-colors hover:bg-app-surface hover:text-brand-wine focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-wine [&.active]:bg-app-surface [&.active]:text-brand-wine dark:text-card-foreground dark:hover:bg-secondary dark:hover:text-foreground dark:focus-visible:outline-ring dark:[&.active]:bg-secondary dark:[&.active]:text-foreground'
const destacado = 'rounded-lg bg-brand-wine px-4 py-2 text-cta text-white transition-colors hover:bg-brand-wine/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-wine dark:bg-primary dark:text-primary-foreground dark:hover:bg-primary-hover dark:focus-visible:outline-ring'

export function Encabezado() {
  const { data } = useQuery(consultaSesion())
  const sesion = data?.data
  const personal = sesion ? esPersonal(sesion.rol) : false
  const verificando = !!useMatch({ from: '/_publico/segundo-factor', shouldThrow: false })
  const navegar = useNavigate()
  const cerrar = useCerrarSesion({
    mutation: {
      onSettled: (_, error) => {
        if (verificando && error && interpretarError(error).status !== 401) {
          toast.error('No se pudo cancelar el inicio de sesión. Intenta de nuevo.')
          return
        }
        navegar({ to: '/', reloadDocument: true })
      },
    },
  })

  return (
    <header className="relative z-10 bg-white text-ink dark:bg-card dark:text-card-foreground">
      <BarraAccesibilidad />
      <div className="bg-white dark:bg-card">
        <div className="mx-auto flex min-h-16 w-full max-w-[1800px] flex-wrap items-center gap-x-4 gap-y-2 px-5 py-2 sm:px-8 lg:px-12 2xl:px-16">
          <Link to="/" className="flex shrink-0 items-center rounded-md focus-visible:outline-2 focus-visible:outline-brand-wine dark:focus-visible:outline-ring">
            <span className="sr-only">Ir al inicio:</span>
            <img src={logo} alt="Gobierno de Coatzacoalcos" width={360} height={79} className="h-auto w-[min(68vw,280px)] dark:hidden" />
            <img src={logoOscuro} alt="Gobierno de Coatzacoalcos" width={1536} height={312} className="hidden h-auto w-[min(68vw,280px)] dark:block" />
          </Link>
          <nav aria-label="Principal" className="ml-auto flex flex-wrap items-center gap-1">
            <Link to="/" className={enlace} activeProps={{ className: 'active' }} activeOptions={{ exact: true }}>Inicio</Link>
            <Link to="/verificar" className={enlace} activeProps={{ className: 'active' }}>Verificar documento</Link>
            {sesion && !personal && (
              <>
                <Link to="/mis-predios" search={{}} className={enlace} activeProps={{ className: 'active' }}>Mis predios</Link>
                <Link to="/mis-tramites" search={{ pagina: 1 }} className={enlace} activeProps={{ className: 'active' }}>Mis trámites</Link>
                <Link to="/recibos" search={{}} className={enlace} activeProps={{ className: 'active' }}>Recibos</Link>
              </>
            )}
            {personal && !verificando ? (
              <Link to="/personal" className={destacado}>Ir al backoffice</Link>
            ) : sesion && verificando ? (
              <button type="button" className={destacado} onClick={() => cerrar.mutate()} disabled={cerrar.isPending}>
                Cancelar inicio de sesión
              </button>
            ) : sesion ? (
              <CuentaEncabezado nombre={sesion.nombre?.trim() || 'Mi cuenta'} cerrando={cerrar.isPending} cerrar={() => cerrar.mutate()} />
            ) : <Link to="/ingreso" className={destacado}>Iniciar sesión</Link>}
          </nav>
        </div>
      </div>
      <div aria-hidden className="h-0.5 bg-brand-wine dark:bg-table-header" />
      <div aria-hidden className="h-0.5 bg-progress" />
    </header>
  )
}
