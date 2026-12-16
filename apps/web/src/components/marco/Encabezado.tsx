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
import { useSinIdentidad } from '@/lib/useSinIdentidad'
import { usePaginaAnterior } from '@/lib/pagina-anterior'
import { cn } from '@/lib/utils'

import { Contenedor } from './Contenedor'
import { Buscador } from './Buscador'
import { CuentaEncabezado } from './CuentaEncabezado'
import { NotificacionesCiudadanas } from './NotificacionesCiudadanas'

const enlace = 'shrink-0 rounded-md px-2.5 whitespace-nowrap py-1.5 text-sd font-semibold text-ink transition-colors hover:bg-app-surface hover:text-brand-wine focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-wine [&.active]:bg-app-surface [&.active]:text-brand-wine dark:text-card-foreground dark:hover:bg-secondary dark:hover:text-foreground dark:focus-visible:outline-ring dark:[&.active]:bg-secondary dark:[&.active]:text-foreground'

export function Encabezado() {
  const { data } = useQuery(consultaSesion())
  const sesion = data?.data
  const personal = sesion ? esPersonal(sesion.rol) : false
  // #958, #973: sin entregar la INE solo quedan el logotipo (sin enlace), «Mi identidad» y la cuenta.
  const sinIdentidad = useSinIdentidad()
  const vePredios = sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS)
  const veTramites = sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_TRAMITES)
  const navega = !sinIdentidad
  const inicio = !!useMatch({ from: '/_publico/', shouldThrow: false })
  const verificando = !!useMatch({ from: '/_publico/segundo-factor', shouldThrow: false })
  // «Trámites del predio» es donde se inicia un trámite: el menú marca «Mis trámites», salvo si se llegó desde Mis predios.
  const anterior = usePaginaAnterior()
  const tramitesDelPredio = !!useMatch({ from: '/_publico/mis-predios/tramites', shouldThrow: false })
  const marcaTramites = tramitesDelPredio && !/^\/mis-predios\/?$/.test(anterior ?? '')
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
    // #1074: fijo arriba al bajar, para buscar (la lupa) y cambiar de sección desde cualquier parte de la página.
    <header className="sticky top-0 z-30 bg-card text-ink dark:text-card-foreground">
      <div className="bg-card">
        {/* #773, #957: logotipo y cuenta siempre en el mismo renglón, la cuenta pegada a la derecha. Hasta tableta los enlaces van en una tira
            debajo que se desliza de lado; en escritorio, entre el logotipo y la cuenta, sin empujarla. */}
        <Contenedor className="flex min-h-16 flex-wrap items-center gap-x-2 gap-y-1 py-2 md:gap-x-4">
          {navega ? (
            <Link to="/" className="flex shrink-0 items-center rounded-md focus-visible:outline-2 focus-visible:outline-brand-wine dark:focus-visible:outline-ring">
              <span className="sr-only">Ir al inicio:</span>
              <Logotipo />
            </Link>
          ) : (
            <div className="flex shrink-0 items-center"><Logotipo /></div>
          )}
          <nav
            aria-label="Principal"
            className="order-last -mx-1 flex basis-full items-center gap-1 overflow-x-auto px-1 py-0.5 lg:order-none lg:mx-0 lg:min-w-0 lg:flex-1 lg:basis-0 lg:flex-wrap lg:justify-end lg:overflow-visible lg:p-0"
          >
            {navega && <Link to="/" className={enlace} activeProps={{ className: 'active' }} activeOptions={{ exact: true }}>Inicio</Link>}
            {navega && <Link to="/verificar" className={enlace} activeProps={{ className: 'active' }}>Verificar documento</Link>}
            {vePredios && navega && <Link to="/mis-predios" search={{}} className={enlace} activeProps={{ className: 'active' }} activeOptions={{ exact: marcaTramites, includeSearch: false }}>Mis predios</Link>}
            {veTramites && navega && <Link to="/mis-tramites" search={{ pagina: 1 }} className={cn(enlace, marcaTramites && 'active')} aria-current={marcaTramites ? 'page' : undefined} activeProps={{ className: 'active' }}>Mis trámites</Link>}
            {vePredios && navega && <Link to="/recibos" search={{}} className={enlace} activeProps={{ className: 'active' }}>Pagos del predial</Link>}
            {(vePredios || sinIdentidad) && !personal && <Link to="/identidad" className={enlace} activeProps={{ className: 'active' }}>Mi identidad</Link>}
            {personal && !verificando && <Button asChild className="shrink-0"><Link to="/personal">Ir al backoffice</Link></Button>}
          </nav>
          {!(personal && !verificando) && (
            <div className="ml-auto flex min-w-0 flex-1 items-center justify-end gap-2 sm:gap-3 lg:ml-0 lg:flex-none lg:shrink-0">
              {!inicio && !verificando && navega && <Buscador />}
              {sesion && verificando ? (
                <Button onClick={() => cerrar.mutate()} disabled={cerrar.isPending}>
                  Cancelar inicio de sesión
                </Button>
              ) : sesion ? (
                <>
                  {!personal && navega && <NotificacionesCiudadanas puedeConsultar={!!veTramites && navega} />}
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

function Logotipo() {
  return <>
    <img src={logo} alt="Gobierno de Coatzacoalcos" width={360} height={79} className="h-8 w-auto md:h-auto md:w-[min(68vw,280px)] dark:hidden" />
    <img src={logoOscuro} alt="Gobierno de Coatzacoalcos" width={1536} height={312} className="hidden h-8 w-auto md:h-auto md:w-[min(68vw,280px)] dark:block" />
  </>
}
