import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { ChipConsulta } from '@/components/consultas/Conversacion'
import { NuevaConsulta } from '@/components/consultas/NuevaConsulta'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Panel } from '@/components/datos/Panel'
import { Skeleton } from '@/components/ui/skeleton'
import { getConsultasQueryOptions, getDetalleQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoFecha } from '@/lib/formato'
import { PERMISOS_MIS_TRAMITES } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'
import { puedeHablarConGestor, TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/_publico/mis-consultas/')({
  // #956: se llega desde el asistente con el folio del trámite en revisión.
  validateSearch: z.object({ folio: z.string().regex(/^CAT-\d{4}-\d{6}$/).optional().catch(undefined) }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_TRAMITES),
  head: () => ({ meta: [{ title: 'Hablar con un Gestor · Catastro Coatzacoalcos' }] }),
  component: () => (
    <RequiereIdentidad>
      <MisConsultas />
    </RequiereIdentidad>
  ),
})

/** #923 (RF-CAS-07), #956: las consultas del ciudadano y, con `folio`, la duda nueva sobre ese trámite. */
function MisConsultas() {
  const { folio } = Route.useSearch()
  const lista = useQuery(getConsultasQueryOptions())
  const consultas = lista.data?.data ?? []
  const abierta = folio ? consultas.find((c) => c.estado === 'abierta' && c.folio === folio) : undefined
  // #975: el formulario solo con un trámite propio que ya se revisa; si no, se dice por qué (la API también lo rechaza).
  const tramite = useQuery({ ...getDetalleQueryOptions(folio ?? ''), enabled: !!folio, retry: false })
  const t = tramite.data?.data
  const puede = !!t && puedeHablarConGestor(t)
  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-6 px-4 py-8 sm:px-6">
      <div className="flex flex-col gap-2">
        <h1 className="text-h2 font-semibold">Hablar con un Gestor</h1>
        <p className="text-muted-foreground">
          Le escribes al Gestor que lleva tu trámite en revisión. Te orienta; no cambia ni resuelve el trámite por aquí.
          Para empezar una consulta, abre «¿Te ayudo?» y elige «Mi caso es otro».
        </p>
      </div>
      {folio && (
        <Panel titulo={`Tu duda sobre ${folio}`} className="min-w-0 gap-3">
          {lista.isPending || tramite.isPending ? <Skeleton className="h-24 w-full" /> : abierta ? (
            <p>
              Ya tienes una consulta abierta sobre este trámite.{' '}
              <Link to="/mis-consultas/$id" params={{ id: abierta.id }} className="font-semibold text-primary underline">Síguela aquí</Link>
            </p>
          ) : puede ? <NuevaConsulta folio={folio} /> : (
            <p role="status">
              Todavía no puedes escribirle a un Gestor sobre este trámite. Podrás hacerlo cuando lo hayas enviado y esté en revisión.
              El pago del predial no se revisa, así que no tiene Gestor. Si tienes una duda, llama al 921 000 0000, ext. 1200.
            </p>
          )}
        </Panel>
      )}
      <section aria-labelledby="mis-consultas" className="flex flex-col gap-3">
        <h2 id="mis-consultas" className="text-h3 font-semibold">Mis consultas</h2>
        {lista.isError ? <ErrorConsulta consulta={lista} /> : lista.isPending ? <Skeleton className="h-24 w-full" /> : consultas.length === 0 ? (
          <p className="text-muted-foreground">Todavía no has escrito ninguna consulta.</p>
        ) : (
          <ul className="flex flex-col divide-y divide-border rounded-lg border">
            {consultas.map((c) => (
              <li key={c.id}>
                <Link to="/mis-consultas/$id" params={{ id: c.id }} className="flex flex-col gap-1 p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
                  <span className="flex flex-wrap items-center gap-2 font-semibold">
                    {c.folio ? `${TIPOS_TRAMITE[c.tipo ?? ''] ?? c.tipo} · ${c.folio}` : 'Consulta general'}
                    <ChipConsulta consulta={c} personal={false} />
                  </span>
                  <span className="text-sd text-muted-foreground">Último mensaje: {formatoFecha(c.ultimo_en)}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </section>
    </div>
  )
}
