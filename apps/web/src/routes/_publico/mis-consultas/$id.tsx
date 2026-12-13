import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { ChipConsulta, Conversacion } from '@/components/consultas/Conversacion'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Skeleton } from '@/components/ui/skeleton'
import { getConsultaQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { idDeRuta } from '@/lib/parametros'
import { PERMISOS_MIS_TRAMITES } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/_publico/mis-consultas/$id')({
  params: { parse: (p) => ({ id: idDeRuta(p.id) }), stringify: (p) => ({ id: String(p.id) }) },
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_TRAMITES),
  head: () => ({ meta: [{ title: 'Consulta con un Gestor · Catastro Coatzacoalcos' }] }),
  component: () => (
    <RequiereIdentidad>
      <MiConsulta />
    </RequiereIdentidad>
  ),
})

/** #923: la conversación del ciudadano con el Gestor. Se vuelve a consultar para ver la respuesta sin recargar. */
function MiConsulta() {
  const { id } = Route.useParams()
  const consulta = useQuery(getConsultaQueryOptions(id, { query: { refetchInterval: 30_000 } }))
  const c = consulta.data?.data
  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-6 px-4 py-8 sm:px-6">
      <EnlaceRegreso to="/mis-consultas">Mis consultas</EnlaceRegreso>
      {consulta.isError ? <ErrorConsulta consulta={consulta} /> : !c ? <Skeleton className="h-64 w-full" /> : (
        <>
          <div className="flex flex-col gap-2">
            <h1 className="flex flex-wrap items-center gap-3 text-h2 font-semibold">
              {c.folio ? `Consulta sobre ${c.folio}` : 'Consulta general'}
              <ChipConsulta consulta={c} personal={false} />
            </h1>
            {c.folio && (
              <p className="text-muted-foreground">
                {TIPOS_TRAMITE[c.tipo ?? ''] ?? c.tipo}.{' '}
                <Link to="/mis-tramites/$folio" params={{ folio: c.folio }} className="font-semibold text-primary underline">Ver el trámite</Link>
              </p>
            )}
          </div>
          <Conversacion consulta={c} personal={false} />
        </>
      )}
    </div>
  )
}
