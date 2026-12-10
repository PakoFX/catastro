import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { z } from 'zod'

import { EsqueletoPago, PaginaPago } from '@/components/pagos/PaginaPago'
import { PasosTramite } from '@/components/tramites/PasosTramite'
import { getDetalleQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { exigirSesion } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/_publico/mis-tramites/$folio_/pago')({
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios', 'tramite:solicitar:instrumento']),
  // `?id=` con el que Openpay regresa del 3D Secure: se verifica una vez al llegar.
  validateSearch: z.object({ id: z.string().regex(/^[a-z0-9]{1,40}$/).optional().catch(undefined) }),
  head: ({ params }) => ({ meta: [{ title: `Pago ${params.folio} · Catastro Coatzacoalcos` }] }),
  component: Pago,
})

function Pago() {
  const { folio } = Route.useParams()
  const { id } = Route.useSearch()
  const detalle = useQuery(getDetalleQueryOptions(folio))
  const t = detalle.data?.data
  const emitido = t && ['pagado', 'por_autorizar', 'emitido'].includes(t.estado)

  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
      <Link to="/mis-tramites/$folio" params={{ folio }} className="flex items-center gap-1 text-sd font-semibold text-primary">
        <ChevronLeft className="size-4" aria-hidden /> Expediente
      </Link>
      <div>
        <h1 className="font-serif text-h1">Pago de tu trámite</h1>
        {/* Renglón reservado: el tipo llega con el detalle sin mover lo de abajo. */}
        <p className="min-h-6 text-muted-foreground">{t && `${TIPOS_TRAMITE[t.tipo] ?? t.tipo} · ${folio}`}</p>
      </div>
      <PasosTramite actual={emitido ? 'Emisión' : 'Pago'} />
      {detalle.isError ? (
        <ErrorConsulta consulta={detalle} />
      ) : !t ? (
        <EsqueletoPago />
      ) : t.estado === 'por_pagar' || emitido ? (
        <PaginaPago folio={folio} cargoRetorno={id} onPagado={() => detalle.refetch()} />
      ) : (
        <p role="status" className="rounded-md bg-muted p-4">
          Este trámite todavía no está listo para pagarse: primero se revisan tus documentos.
        </p>
      )}
    </div>
  )
}
