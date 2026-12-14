import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowLeft, MapPin } from 'lucide-react'
import type { ReactNode } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'

import foto from '@/assets/coatzacoalcos-aereo.webp'
import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { Chip } from '@/components/datos/Chip'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { AvisoTramiteElegido } from '@/components/predios/AvisoTramiteElegido'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { TramitesDelPredio } from '@/components/predios/TramitesDelPredio'
import { Skeleton } from '@/components/ui/skeleton'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { tipoServicio } from '@/lib/fichas-servicios'
import { formatoClave, formatoDireccion, formatoSuperficie } from '@/lib/formato'
import { PERMISOS_MIS_PREDIOS, puedeAbrirServicio } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-predios/tramites')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(''),
    tipo: tipoServicio.optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_PREDIOS),
  head: () => ({ meta: [{ title: 'Trámites del predio · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaTramites /></RequiereIdentidad>,
})

function PaginaTramites() {
  const { predio, tipo } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const consulta = useQuery(getMisPrediosQueryOptions())
  const predios = consulta.data?.data ?? []
  const actual = predio === undefined && predios.length === 1 ? predios[0] : predios.find((p) => p.uuid === predio)
  const elegido = tipo && puedeAbrirServicio(sesion, tipo) ? tipo : undefined
  const selector = <ListaMisPredios predios={predios} seleccionado={actual?.uuid} puedeAgregar={false}
    claseEtiqueta={actual ? 'sr-only' : undefined}
    onSeleccionar={(uuid) => navegar({ search: { predio: uuid, tipo: elegido }, replace: true, resetScroll: false })} />

  function iniciado(t: DetalleTramiteOutput) {
    toast.success(`Trámite ${t.folio} recibido; ahora sube tus documentos`)
    navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
  }

  return (
    <div className="mx-auto grid max-w-7xl gap-4 px-5 py-5 sm:gap-8 sm:px-8 sm:py-10">
      <Link to="/mis-predios" search={{ predio: actual?.uuid }}
        className="inline-flex min-h-12 w-fit items-center gap-2 rounded-md text-b1 font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
        <ArrowLeft className="size-5" aria-hidden /> Volver a Mis predios
      </Link>
      <header className="relative isolate overflow-hidden rounded-2xl border-b-4 border-progress bg-brand-wine px-5 py-5 text-white sm:px-10 sm:py-11">
        <img src={foto} alt="" className="absolute inset-y-0 right-0 -z-20 size-full object-cover object-center opacity-45 sm:w-2/3 sm:opacity-80" />
        <div aria-hidden className="absolute inset-0 -z-10 bg-brand-wine/75 sm:bg-transparent sm:bg-linear-to-r sm:from-brand-wine sm:via-brand-wine sm:to-brand-wine/35" />
        <h1 className="font-serif text-3xl leading-tight font-bold sm:text-h0">Trámites del predio</h1>
        <p className="mt-2 max-w-xl text-b1 sm:mt-3">Solicita documentos, consulta recibos o pide un cambio en tu predio.</p>
      </header>

      {consulta.isError ? <ErrorConsulta consulta={consulta} /> : (
        <div className="grid min-w-0 items-start gap-5 lg:grid-cols-[19rem_minmax(0,1fr)] lg:gap-8 xl:grid-cols-[21rem_minmax(0,1fr)]">
          {consulta.isPending ? (
            <>
              <Skeleton className="h-56 rounded-2xl" />
              <Skeleton className="h-64 rounded-2xl" />
            </>
          ) : (
            <>
              <section aria-labelledby="resumen-predio" className="grid min-w-0 gap-3 rounded-2xl border border-border bg-card p-4 shadow-sm sm:gap-4 sm:p-6">
                <h2 id="resumen-predio" className="text-sh1 text-primary">{actual ? 'Predio seleccionado' : 'Elige un predio'}</h2>
                {predio !== undefined && !actual && <p role="status" className="text-b1 text-muted-foreground">No encontramos ese predio en tu cuenta.</p>}
                {actual ? <ResumenPredio predio={actual} selector={predios.length > 1 ? selector : undefined} /> : selector}
              </section>
              <div className="grid min-w-0 gap-5">
                {elegido && (
                  <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border bg-card px-4 py-3">
                    <AvisoTramiteElegido tipo={elegido} predio={actual?.uuid} />
                    <Link to="/mis-predios/tramites" search={{ predio: actual?.uuid }}
                      className="inline-flex min-h-12 items-center rounded-md font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">
                      Ver todos los trámites
                    </Link>
                  </div>
                )}
                {actual && <TramitesDelPredio key={actual.uuid} predio={actual} predios={predios} permisos={sesion.permisos} elegido={elegido} onSolicitado={iniciado} />}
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
    <>
      <div className="flex min-w-0 items-start gap-3">
        <span className="grid size-10 shrink-0 place-items-center rounded-xl bg-primary/10 text-primary">
          <MapPin className="size-5" aria-hidden />
        </span>
        <div className="min-w-0 flex-1 wrap-anywhere">
          {selector ?? <p className="font-semibold">{formatoDireccion(predio, { incluirColonia: false })}</p>}
          {predio.colonia && <p className="mt-1 text-sd text-muted-foreground">{predio.colonia}</p>}
        </div>
      </div>
      <dl className="flex flex-wrap items-end justify-between gap-3 border-t border-border pt-3 text-sd">
        <div className="min-w-0 basis-full">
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
    </>
  )
}
