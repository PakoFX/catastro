import { useQuery } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { CircleAlert, CircleCheck, MapPin } from 'lucide-react'
import type { ReactNode } from 'react'
import { toast } from 'sonner'

import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { AvisoTramiteElegido } from '@/components/predios/AvisoTramiteElegido'
import { AvisoVinculoPendiente } from '@/components/predios/AvisoVinculoPendiente'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { TramitesDelPredio } from '@/components/predios/TramitesDelPredio'
import { Skeleton } from '@/components/ui/skeleton'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import type { TipoServicio } from '@/lib/fichas-servicios'
import { formatoClave, formatoDireccion, formatoSuperficie } from '@/lib/formato'

/**
 * El predio elegido y los trámites que se le pueden pedir (#1059). Lo usan «Trámites del predio» y, arriba de la
 * lista, «Mis trámites» (#1128). `predio` y `tipo` vienen de la URL de cada página; `onElegir` cambia el predio.
 * `todos` = enlace «Ver todos los trámites» cuando se llegó con un trámite elegido.
 */
export function SeccionTramitesDelPredio({
  predio,
  elegido,
  permisos,
  onElegir,
  todos,
  sinPredios,
  compacta = false,
}: {
  predio: string | undefined
  elegido?: TipoServicio
  permisos: string[]
  onElegir: (uuid: string) => void
  todos?: ReactNode
  /** Qué decir si la cuenta no tiene predios. */
  sinPredios?: ReactNode
  /** Sin el aviso «Selecciona un predio…» mientras no se elige: en «Mis trámites» la lista va justo abajo. */
  compacta?: boolean
}) {
  const navegar = useNavigate()
  const consulta = useQuery(getMisPrediosQueryOptions())
  const predios = consulta.data?.data ?? []
  const actual = predio === undefined && predios.length === 1 ? predios[0] : predios.find((p) => p.uuid === predio)
  const selector = <ListaMisPredios predios={predios} seleccionado={actual?.uuid} puedeAgregar={false}
    claseEtiqueta={actual ? 'sr-only' : undefined} onSeleccionar={onElegir} />

  function iniciado(t: DetalleTramiteOutput) {
    toast.success(`Trámite ${t.folio} recibido; ${t.requisitos.length > 0 ? 'ahora sube tus documentos' : 'ahora acéptalo y envíalo'}`)
    void navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
  }

  if (consulta.isError) return <ErrorConsulta consulta={consulta} />
  if (consulta.isPending) {
    return (
      <div className="grid min-w-0 gap-6 sm:gap-9">
        <Skeleton className="h-52 rounded-2xl md:h-36" />
        <Skeleton className="h-64 rounded-2xl" />
      </div>
    )
  }
  if (predios.length === 0 && sinPredios) return <>{sinPredios}</>
  return (
    <div className="grid min-w-0 gap-6 sm:gap-9">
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
            {todos}
          </div>
        )}
      </section>
      <div className="grid min-w-0 gap-5 empty:hidden">
        {actual && <TramitesDelPredio key={actual.uuid} predio={actual} permisos={permisos} elegido={elegido} onSolicitado={iniciado} />}
        {!actual && permisos.includes('predio:vincular:propios') && <AvisoVinculoPendiente />}
        {!actual && predios.length > 0 && !elegido && !compacta && (
          <p className="rounded-2xl border border-dashed border-border p-5 text-b1 text-muted-foreground">Selecciona un predio para ver sus trámites.</p>
        )}
      </div>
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
          <dt className="text-muted-foreground">Predial</dt>
          {/* Kat: como los demás datos, texto con su icono; la píldora estirada se veía fea. */}
          <dd className={`inline-flex items-center gap-1.5 font-semibold ${predio.al_corriente ? 'text-success-fg' : 'text-warning-fg'}`}>
            {predio.al_corriente ? <CircleCheck className="size-4" aria-hidden /> : <CircleAlert className="size-4" aria-hidden />}
            {predio.al_corriente ? 'Al corriente' : 'Con adeudo'}
          </dd>
        </div>
      </dl>
    </div>
  )
}
