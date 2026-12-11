import { useQuery } from '@tanstack/react-query'
import { Link, useMatch, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'

import logo from '@/assets/logo-institucional-coatzacoalcos.png'
import logoOscuro from '@/assets/logo-coatzacoalcos.webp'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useCerrarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { PERMISOS_MIS_PREDIOS, PERMISOS_MIS_TRAMITES, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'

import { Contenedor } from './Contenedor'
import { BarraAccesibilidad } from './BarraAccesibilidad'
import { CuentaEncabezado } from './CuentaEncabezado'

const enlace = 'rounded-md px-2.5 py-1.5 text-sd font-semibold text-ink transition-colors hover:bg-app-surface hover:text-brand-wine focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-wine [&.active]:bg-app-surface [&.active]:text-brand-wine dark:text-card-foreground dark:hover:bg-secondary dark:hover:text-foreground dark:focus-visible:outline-ring dark:[&.active]:bg-secondary dark:[&.active]:text-foreground'

export function Encabezado() {
  const { data } = useQuery(consultaSesion())
  const sesion = data?.data
  const personal = sesion ? esPersonal(sesion.rol) : false
  const vePredios = sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS)
  const veTramites = sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_TRAMITES)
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
    <header className="relative z-10 bg-card text-ink dark:text-card-foreground">
      <BarraAccesibilidad />
      <div className="bg-card">
        <Contenedor className="flex min-h-16 flex-wrap items-center gap-x-4 gap-y-2 py-2">
          <Link to="/" className="flex shrink-0 items-center rounded-md focus-visible:outline-2 focus-visible:outline-brand-wine dark:focus-visible:outline-ring">
            <span className="sr-only">Ir al inicio:</span>
            <img src={logo} alt="Gobierno de Coatzacoalcos" width={360} height={79} className="h-auto w-[min(68vw,280px)] dark:hidden" />
            <img src={logoOscuro} alt="Gobierno de Coatzacoalcos" width={1536} height={312} className="hidden h-auto w-[min(68vw,280px)] dark:block" />
          </Link>
          <nav aria-label="Principal" className="ml-auto flex flex-wrap items-center gap-1">
            <Link to="/" className={enlace} activeProps={{ className: 'active' }} activeOptions={{ exact: true }}>Inicio</Link>
            <Link to="/verificar" className={enlace} activeProps={{ className: 'active' }}>Verificar documento</Link>
            {vePredios && <Link to="/mis-predios" search={{}} className={enlace} activeProps={{ className: 'active' }}>Mis predios</Link>}
            {veTramites && <Link to="/mis-tramites" search={{ pagina: 1 }} className={enlace} activeProps={{ className: 'active' }}>Mis trámites</Link>}
            {vePredios && <Link to="/recibos" search={{}} className={enlace} activeProps={{ className: 'active' }}>Recibos</Link>}
            {vePredios && !personal && <Link to="/identidad" className={enlace} activeProps={{ className: 'active' }}>Mi identidad</Link>}
            {personal && !verificando ? (
              <Button asChild><Link to="/personal">Ir al backoffice</Link></Button>
            ) : sesion && verificando ? (
              <Button onClick={() => cerrar.mutate()} disabled={cerrar.isPending}>
                Cancelar inicio de sesión
              </Button>
            ) : sesion ? (
              <CuentaEncabezado nombre={sesion.nombre?.trim() || 'Mi cuenta'} cerrando={cerrar.isPending} cerrar={() => cerrar.mutate()} />
            ) : <Button asChild><Link to="/ingreso">Iniciar sesión</Link></Button>}
          </nav>
        </Contenedor>
      </div>
      <div aria-hidden className="h-0.5 bg-brand-wine dark:bg-table-header" />
      <div aria-hidden className="h-0.5 bg-progress" />
    </header>
  )
}
