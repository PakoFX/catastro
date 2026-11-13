import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import { useDeferredValue, useEffect, useState } from 'react'
import { z } from 'zod'

import { Chip } from '@/components/datos/Chip'
import { AccionesDirector, AccionesEditor } from '@/components/editor/AccionesOrden'
import { MapaEditor } from '@/components/editor/MapaEditor'
import { ResumenTrazo } from '@/components/editor/ResumenTrazo'
import { TablaVertices } from '@/components/editor/TablaVertices'
import { Skeleton } from '@/components/ui/skeleton'
import { getDetalleOrdenQueryKey, getDetalleOrdenQueryOptions, getListarOrdenesQueryKey, validarTrazo } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleOrdenOutput } from '@/lib/api/modelos'
import { consultaSesion } from '@/lib/sesion'
import { estadoOt, folioOt, verticesDe, type Vertice } from '@/lib/ordenes'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/personal/ordenes/$id')({
  params: { parse: (p) => ({ id: z.coerce.number().int().positive().parse(p.id) }), stringify: (p) => ({ id: String(p.id) }) },
  head: ({ params }) => ({ meta: [{ title: `Orden ${params.id} · Editor cartográfico` }] }),
  component: Orden,
})

function Orden() {
  const { id } = Route.useParams()
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleOrdenQueryOptions(id))
  const permisos = useQuery(consultaSesion()).data?.data.permisos ?? []
  const o = detalle.data?.data
  const [vertices, setVertices] = useState<Vertice[]>([])
  useEffect(() => setVertices(verticesDe(o?.borrador)), [o?.borrador])

  const editable = !!o && permisos.includes('predio:trazar:ot') && ['abierta', 'en_trazo'].includes(o.estado)
  const autoriza = !!o && permisos.includes('movimiento:autorizar:todos') && o.estado === 'por_autorizar'
  // Validación en vivo (RF-EDI-03): una consulta por cada trazo distinto; la última respuesta se queda mientras llega la nueva.
  const pendientes = useDeferredValue(vertices)
  const enVivo = useQuery({
    queryKey: ['validar-trazo', id, pendientes],
    queryFn: ({ signal }) => validarTrazo(id, { vertices: pendientes }, { signal }),
    enabled: editable && pendientes.length >= 3,
    placeholderData: keepPreviousData,
    staleTime: Infinity,
  })
  const validacion = editable ? (vertices.length >= 3 ? enVivo.data?.data : null) : o?.validacion

  async function actualizar(nuevo: DetalleOrdenOutput) {
    queryClient.setQueryData(getDetalleOrdenQueryKey(id), { ...detalle.data!, data: nuevo })
    await queryClient.invalidateQueries({ queryKey: getDetalleOrdenQueryKey(id) })
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarOrdenesQueryKey()[0]) })
  }

  if (!o) return <Skeleton className="h-[calc(100dvh-10rem)] w-full" />
  const e = estadoOt(o.estado)
  return (
    <div className="flex flex-col gap-4">
      <Link to="/personal/ordenes" className="flex items-center gap-1 text-sd font-semibold text-primary">
        <ArrowLeft className="size-4" aria-hidden /> Órdenes de trabajo
      </Link>
      <div className="grid grid-cols-1 gap-4 lg:h-[calc(100dvh-10rem)] lg:grid-cols-[minmax(0,1fr)_minmax(360px,440px)]">
        <MapaEditor vertices={vertices} onCambiar={setVertices} editable={editable} caja={o.caja_colonia}>
          <div className="flex items-center gap-3 rounded-lg border bg-card px-4 py-2.5 shadow-md">
            <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
            <span className="text-sd">
              {o.clave ? `Clave ${o.clave}` : validacion?.manzana ? `Trazando en la manzana ${validacion.manzana}` : 'Sin manzana todavía'}
            </span>
          </div>
        </MapaEditor>
        <aside className="flex flex-col gap-5 rounded-md border bg-card p-6 *:shrink-0 lg:overflow-y-auto">
          <div>
            <p className="text-sd text-muted-foreground">Orden de trabajo</p>
            <div className="flex items-center gap-3">
              <h1 className="font-mono text-h2">{folioOt(o.id, o.abierta_en)}</h1>
              <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
            </div>
            <p className="text-sd text-muted-foreground">
              {TIPOS_TRAMITE[o.tipo] ?? o.tipo} · {o.titular} · trámite{' '}
              <Link to="/personal/bandeja/$folio" params={{ folio: o.tramite_folio }} className="font-mono text-primary underline">
                {o.tramite_folio}
              </Link>
            </p>
            {o.domicilio && <p className="text-sd">Domicilio declarado: {o.domicilio}</p>}
          </div>
          {o.observaciones && o.estado === 'en_trazo' && (
            <p role="alert" className="rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
              Regresado por el Director: {o.observaciones}
            </p>
          )}
          <TablaVertices vertices={vertices} onCambiar={setVertices} editable={editable} />
          <ResumenTrazo validacion={validacion} superficie={o.superficie_escritura} />
          {editable && (
            <AccionesEditor
              orden={o}
              vertices={vertices}
              listo={vertices.length >= 3 && validacion?.problema === null && !enVivo.isFetching}
              onCambio={actualizar}
              onDescartar={() => setVertices([])}
            />
          )}
          {autoriza && <AccionesDirector orden={o} onCambio={actualizar} />}
        </aside>
      </div>
    </div>
  )
}
