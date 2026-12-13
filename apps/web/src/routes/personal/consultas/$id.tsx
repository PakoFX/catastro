import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'

import { ChipConsulta, Conversacion } from '@/components/consultas/Conversacion'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Skeleton } from '@/components/ui/skeleton'
import { getConsultaQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { idDeRuta } from '@/lib/parametros'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/personal/consultas/$id')({
  params: { parse: (p) => ({ id: idDeRuta(p.id) }), stringify: (p) => ({ id: String(p.id) }) },
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['tramite:ver:todos']),
  head: () => ({ meta: [{ title: 'Consulta · Backoffice Catastro' }] }),
  component: ConsultaPersonal,
})

/** #923: el Gestor que la atiende contesta y la cierra; los demás la leen. */
function ConsultaPersonal() {
  const { id } = Route.useParams()
  const consulta = useQuery(getConsultaQueryOptions(id, { query: { refetchInterval: 30_000 } }))
  const c = consulta.data?.data
  return (
    <AnchoPagina tipo="datos">
      <EnlaceRegreso to="/personal/consultas">Consultas de ciudadanos</EnlaceRegreso>
      {consulta.isError ? <ErrorConsulta consulta={consulta} /> : !c ? <Skeleton className="h-64 w-full" /> : (
        <div className="flex max-w-3xl flex-col gap-4">
          <div className="flex flex-col gap-1">
            <h1 className="flex flex-wrap items-center gap-3 font-serif text-h1 font-normal">
              {c.folio ? `Consulta sobre ${c.folio}` : 'Consulta general'}
              <ChipConsulta consulta={c} personal />
            </h1>
            <p className="text-muted-foreground">
              De {c.solicitante ?? 'un ciudadano'}{c.folio && <> · {TIPOS_TRAMITE[c.tipo ?? ''] ?? c.tipo} ·{' '}
                <Link to="/personal/bandeja/$folio" params={{ folio: c.folio }} className="font-semibold text-primary underline">Ver el expediente</Link></>}
            </p>
            <p className="text-sd text-muted-foreground">Por aquí solo se orienta: no pidas datos personales y, si hace falta un trámite, enlázalo.</p>
          </div>
          <Conversacion consulta={c} personal />
        </div>
      )}
    </AnchoPagina>
  )
}
