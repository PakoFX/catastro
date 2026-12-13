import { useQuery } from '@tanstack/react-query'
import { Link, useMatch, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'

import logo from '@/assets/logo-institucional-coatzacoalcos.png'
import logoOscuro from '@/assets/logo-coatzacoalcos.webp'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { getMiIdentidadQueryOptions, useCerrarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { faltaEntregarIdentidad } from '@/lib/identidad-abierta'
import { PERMISOS_MIS_PREDIOS, PERMISOS_MIS_TRAMITES, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'

import { Contenedor } from './Contenedor'
import { BarraAccesibilidad } from './BarraAccesibilidad'
import { CuentaEncabezado } from './CuentaEncabezado'
import { NotificacionesCiudadanas } from './NotificacionesCiudadanas'

const enlace = 'shrink-0 rounded-md px-2.5 whitespace-nowrap py-1.5 text-sd font-semibold text-ink transition-colors hover:bg-app-surface hover:text-brand-wine focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-wine [&.active]:bg-app-surface [&.active]:text-brand-wine dark:text-card-foreground dark:hover:bg-secondary dark:hover:text-foreground dark:focus-visible:outline-ring dark:[&.active]:bg-secondary dark:[&.active]:text-foreground'

export function Encabezado() {
  const { data } = useQuery(consultaSesion())
  const sesion = data?.data
  const personal = sesion ? esPersonal(sesion.rol) : false
  // #958: sin entregar la INE solo quedan «Verificar documento» y «Mi identidad».
  const identidad = useQuery(getMiIdentidadQueryOptions({ query: { enabled: !!sesion && !personal, retry: false } }))
  const sinIdentidad = faltaEntregarIdentidad(sesion, identidad.data?.data)
  const vePredios = sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS)
  const veTramites = sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_TRAMITES)
  const navega = !sinIdentidad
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
        {/* #773: en teléfono va como la barra del personal: logotipo y cuenta en un renglón y los enlaces en una tira que se desliza de lado. */}
        <Contenedor className="flex min-h-16 flex-wrap items-center gap-x-2 gap-y-1 py-2 md:gap-x-4">
          <Link to="/" className="flex shrink-0 items-center rounded-md focus-visible:outline-2 focus-visible:outline-brand-wine dark:focus-visible:outline-ring">
            <span className="sr-only">Ir al inicio:</span>
            <img src={logo} alt="Gobierno de Coatzacoalcos" width={360} height={79} className="h-8 w-auto md:h-auto md:w-[min(68vw,280px)] dark:hidden" />
            <img src={logoOscuro} alt="Gobierno de Coatzacoalcos" width={1536} height={312} className="hidden h-8 w-auto md:h-auto md:w-[min(68vw,280px)] dark:block" />
          </Link>
          <nav
            aria-label="Principal"
            className="order-last -mx-1 flex basis-full items-center gap-1 overflow-x-auto px-1 py-0.5 md:order-none md:mx-0 md:ml-auto md:basis-auto md:flex-wrap md:overflow-visible md:p-0"
          >
            {navega && <Link to="/" className={enlace} activeProps={{ className: 'active' }} activeOptions={{ exact: true }}>Inicio</Link>}
            <Link to="/verificar" className={enlace} activeProps={{ className: 'active' }}>Verificar documento</Link>
            {vePredios && navega && <Link to="/mis-predios" search={{}} className={enlace} activeProps={{ className: 'active' }}>Mis predios</Link>}
            {veTramites && navega && <Link to="/mis-tramites" search={{ pagina: 1 }} className={enlace} activeProps={{ className: 'active' }}>Mis trámites</Link>}
            {veTramites && navega && !personal && <Link to="/mis-consultas" className={enlace} activeProps={{ className: 'active' }}>Hablar con un Gestor</Link>}
            {vePredios && navega && <Link to="/recibos" search={{}} className={enlace} activeProps={{ className: 'active' }}>Mis recibos</Link>}
            {vePredios && !personal && <Link to="/identidad" className={enlace} activeProps={{ className: 'active' }}>Mi identidad</Link>}
            {personal && !verificando && <Button asChild className="shrink-0"><Link to="/personal">Ir al backoffice</Link></Button>}
          </nav>
          {!(personal && !verificando) && (
            <div className="ml-auto flex min-w-0 flex-1 items-center justify-end md:ml-0 md:flex-none">
              {sesion && verificando ? (
                <Button onClick={() => cerrar.mutate()} disabled={cerrar.isPending}>
                  Cancelar inicio de sesión
                </Button>
              ) : sesion ? (
                <>
                  {!personal && <NotificacionesCiudadanas puedeConsultar={!!veTramites && navega} />}
                  <CuentaEncabezado nombre={sesion.nombre?.trim() || 'Mi cuenta'} cerrando={cerrar.isPending} cerrar={() => cerrar.mutate()} />
                </>
              ) : <Button asChild><Link to="/ingreso">Iniciar sesión</Link></Button>}
            </div>
          )}
        </Contenedor>
      </div>
      <div aria-hidden className="h-0.5 bg-brand-wine dark:bg-table-header" />
      <div aria-hidden className="h-0.5 bg-progress" />
    </header>
  )
}
