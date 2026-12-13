import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { ChipConsulta } from '@/components/consultas/Conversacion'
import { NuevaConsulta } from '@/components/consultas/NuevaConsulta'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Panel } from '@/components/datos/Panel'
import { Skeleton } from '@/components/ui/skeleton'
import { getConsultasQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoFecha } from '@/lib/formato'
import { PERMISOS_MIS_TRAMITES } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/_publico/mis-consultas/')({
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_TRAMITES),
  head: () => ({ meta: [{ title: 'Hablar con un Gestor · Catastro Coatzacoalcos' }] }),
  component: () => (
    <RequiereIdentidad>
      <MisConsultas />
    </RequiereIdentidad>
  ),
})

/** #923 (RF-CAS-07): las consultas del ciudadano y una general nueva. */
function MisConsultas() {
  const lista = useQuery(getConsultasQueryOptions())
  const consultas = lista.data?.data ?? []
  const generalAbierta = consultas.find((c) => c.estado === 'abierta' && !c.folio)
  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-6 px-4 py-8 sm:px-6">
      <div className="flex flex-col gap-2">
        <h1 className="text-h2 font-semibold">Hablar con un Gestor</h1>
        <p className="text-muted-foreground">
          Si tu duda es sobre un trámite que ya pediste, escríbela desde ese trámite en «Mis trámites»: la atiende el Gestor que lo lleva.
        </p>
      </div>
      <Panel titulo="Nueva consulta general" className="min-w-0 gap-3">
        {generalAbierta ? (
          <p>
            Ya tienes una consulta general abierta.{' '}
            <Link to="/mis-consultas/$id" params={{ id: generalAbierta.id }} className="font-semibold text-primary underline">Síguela aquí</Link>
          </p>
        ) : <NuevaConsulta />}
      </Panel>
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
