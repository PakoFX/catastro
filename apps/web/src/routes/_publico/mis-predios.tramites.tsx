import { useQuery } from '@tanstack/react-query'
import { Link, Navigate, createFileRoute } from '@tanstack/react-router'
import { MapPin } from 'lucide-react'
import type { ReactNode } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'

import foto from '@/assets/coatzacoalcos-aereo.webp'
import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { Chip } from '@/components/datos/Chip'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { AvisoTramiteElegido } from '@/components/predios/AvisoTramiteElegido'
import { AvisoVinculoPendiente } from '@/components/predios/AvisoVinculoPendiente'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { TramitesDelPredio } from '@/components/predios/TramitesDelPredio'
import { Skeleton } from '@/components/ui/skeleton'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { servicioDelPredio, tipoMovimiento } from '@/lib/fichas-servicios'
import { formatoClave, formatoDireccion, formatoSuperficie } from '@/lib/formato'
import { textoVolver, usePaginaAnterior } from '@/lib/pagina-anterior'
import { PERMISOS_MIS_PREDIOS, puedeAbrirServicio } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-predios/tramites')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(''),
    tipo: servicioDelPredio.optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_PREDIOS),
  head: () => ({ meta: [{ title: 'Trámites del predio · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaTramites /></RequiereIdentidad>,
})

function PaginaTramites() {
  const { predio, tipo } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const anterior = usePaginaAnterior()
  const consulta = useQuery(getMisPrediosQueryOptions())
  const predios = consulta.data?.data ?? []
  const actual = predio === undefined && predios.length === 1 ? predios[0] : predios.find((p) => p.uuid === predio)
  const elegido = tipo && puedeAbrirServicio(sesion, tipo) ? tipo : undefined
  // #1130: con el movimiento ya elegido (ficha, asistente) no se vuelve a elegir: su pantalla es la única confirmación.
  const movimiento = tipoMovimiento.safeParse(elegido).data
  const selector = <ListaMisPredios predios={predios} seleccionado={actual?.uuid} puedeAgregar={false}
    claseEtiqueta={actual ? 'sr-only' : undefined}
    onSeleccionar={(uuid) => movimiento
      ? navegar({ to: '/mis-predios/movimiento', search: { tipo: movimiento, predio: uuid } })
      : navegar({ search: { predio: uuid, tipo: elegido }, replace: true, resetScroll: false })} />

  function iniciado(t: DetalleTramiteOutput) {
    toast.success(`Trámite ${t.folio} recibido; ${t.requisitos.length > 0 ? 'ahora sube tus documentos' : 'ahora acéptalo y envíalo'}`)
    navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
  }

  if (movimiento && actual) return <Navigate to="/mis-predios/movimiento" search={{ tipo: movimiento, predio: actual.uuid }} replace />

  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-5 px-4 pt-4 pb-9 sm:gap-8 sm:px-6 sm:pt-5 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-2 sm:gap-3">
        {/* #1046: regresa a la página de la que se llegó y dice cuál; abierta directo, va a Mis predios. */}
        <EnlaceRegreso to="/mis-predios" search={{ predio: actual?.uuid }} textoRegreso={textoVolver(anterior) ?? 'Regresar'}
          className="min-h-12 gap-2 rounded-md text-b1 underline-offset-4 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring [&>svg]:size-5">
          Volver a Mis predios
        </EnlaceRegreso>
        <header className="relative isolate overflow-hidden rounded-2xl border-b-4 border-progress bg-brand-wine px-5 py-5 text-white sm:px-8 sm:py-8 lg:px-10">
          <img src={foto} alt="" className="absolute inset-y-0 right-0 -z-20 size-full object-cover object-center opacity-45 sm:w-2/3 sm:opacity-80" />
          <div aria-hidden className="absolute inset-0 -z-10 bg-brand-wine/75 sm:bg-transparent sm:bg-linear-to-r sm:from-brand-wine sm:via-brand-wine sm:to-brand-wine/35" />
          <h1 className="font-serif text-3xl leading-tight font-bold sm:text-h0">Trámites del predio</h1>
          <p className="mt-2 max-w-xl text-b1 sm:mt-3">Solicita documentos, consulta recibos o pide un cambio en tu predio.</p>
        </header>
      </div>

      {consulta.isError ? <ErrorConsulta consulta={consulta} /> : (
        <div className="grid min-w-0 gap-6 sm:gap-9">
          {consulta.isPending ? (
            <>
              <Skeleton className="h-52 rounded-2xl md:h-36" />
              <Skeleton className="h-64 rounded-2xl" />
            </>
          ) : (
            <>
              {/* #1059: el predio y el trámite elegido van en un solo bloque. */}
              <section aria-labelledby="resumen-predio" className="grid min-w-0 gap-4 rounded-2xl border border-border bg-card p-4 sm:p-6 lg:px-7">
                {actual ? <ResumenPredio predio={actual} selector={predios.length > 1 ? selector : undefined} /> : (
                  <>
                    <h2 id="resumen-predio" className="text-sh1 text-primary">Elige un predio</h2>
                    {predio !== undefined && <p role="status" className="text-b1 text-muted-foreground">No encontramos ese predio en tu cuenta.</p>}
                    <div className="w-full max-w-md">{selector}</div>
                  </>
                )}
                {elegido && (
                  <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border pt-4">
                    <AvisoTramiteElegido tipo={elegido} predio={actual?.uuid} />
                    <Link to="/mis-predios/tramites" search={{ predio: actual?.uuid }} replace
                      className="inline-flex min-h-12 items-center rounded-md font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">
                      Ver todos los trámites
                    </Link>
                  </div>
                )}
              </section>
              <div className="grid min-w-0 gap-5">
                {actual && <TramitesDelPredio key={actual.uuid} predio={actual} permisos={sesion.permisos} elegido={elegido} onSolicitado={iniciado} />}
                {!actual && sesion.permisos.includes('predio:vincular:propios') && <AvisoVinculoPendiente />}
                {!actual && predios.length > 0 && !elegido && (
                  <p className="rounded-2xl border border-dashed border-border p-5 text-b1 text-muted-foreground">Selecciona un predio para ver sus trámites.</p>
                )}
              </div>
            </>
          )}
        </div>
      )}
    </div>
  )
}

function ResumenPredio({ predio, selector }: { predio: MiPredioOutput; selector?: ReactNode }) {
  return (
    <div className="grid min-w-0 items-center gap-4 md:grid-cols-[minmax(0,1fr)_minmax(0,1.5fr)] md:gap-6 lg:gap-8">
      <div className="grid min-w-0 gap-3">
        <h2 id="resumen-predio" className="text-sh1 text-primary">Predio seleccionado</h2>
        <div className="flex min-w-0 items-start gap-3">
          <span className="grid size-10 shrink-0 place-items-center rounded-xl bg-primary/10 text-primary">
            <MapPin className="size-5" aria-hidden />
          </span>
          <div className="min-w-0 flex-1 wrap-anywhere">
            {selector ?? <p className="font-semibold">{formatoDireccion(predio, { incluirColonia: false })}</p>}
            {predio.colonia && <p className="mt-1 text-sd text-muted-foreground">{predio.colonia}</p>}
          </div>
        </div>
      </div>
      <dl className="grid grid-cols-2 items-start gap-3 border-t border-border pt-4 text-sd md:border-t-0 md:border-l md:pt-0 md:pl-6 lg:pl-8 xl:flex xl:flex-wrap xl:justify-between xl:gap-x-6">
        <div className="col-span-2 min-w-0">
          <dt className="text-muted-foreground">Clave catastral</dt>
          <dd className="font-mono font-semibold wrap-anywhere">{predio.clave ? formatoClave(predio.clave) : 'Sin clave asignada'}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">Superficie</dt>
          <dd className="font-semibold">{formatoSuperficie(predio.superficie_m2)}</dd>
        </div>
        <div>
          <dt className="mb-1 text-muted-foreground">Predial</dt>
          <dd><Chip tamano="chico" tono={predio.al_corriente ? 'exito' : 'aviso'}>{predio.al_corriente ? 'Al corriente' : 'Con adeudo'}</Chip></dd>
        </div>
      </dl>
    </div>
  )
}
