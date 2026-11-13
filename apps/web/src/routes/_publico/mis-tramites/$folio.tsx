import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import { toast } from 'sonner'
import { z } from 'zod'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { PanelPago } from '@/components/pagos/PanelPago'
import { FichaTramite } from '@/components/tramites/FichaTramite'
import { SubirDocumento } from '@/components/tramites/SubirDocumento'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { getDetalleQueryKey, getDetalleQueryOptions, getMisTramitesQueryKey, useCancelar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-tramites/$folio')({
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios', 'tramite:solicitar:instrumento']),
  validateSearch: z.object({ id: z.string().regex(/^[a-z0-9]{1,40}$/).optional().catch(undefined) }),
  head: ({ params }) => ({ meta: [{ title: `${params.folio} · Catastro Coatzacoalcos` }] }),
  component: MiTramite,
})

function MiTramite() {
  const { folio } = Route.useParams()
  const { id } = Route.useSearch()
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleQueryOptions(folio))
  const cancelar = useCancelar()
  const t = detalle.data?.data

  // La respuesta trae el detalle ya actualizado: se pone en caché y se refresca la lista.
  async function actualizar(nuevo: DetalleTramiteOutput) {
    queryClient.setQueryData(getDetalleQueryKey(folio), { ...detalle.data, data: nuevo })
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getMisTramitesQueryKey()[0]) })
  }

  async function alCancelar() {
    const r = await cancelar.mutateAsync({ folio })
    await actualizar(r.data)
    toast.success(`Trámite ${folio} cancelado`)
  }

  const recibeDocumentos = t?.estado === 'recibido' || t?.estado === 'observaciones'

  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
      <Link to="/mis-tramites" search={{ pagina: 1 }} className="flex items-center gap-1 text-sd font-semibold text-primary">
        <ArrowLeft className="size-4" aria-hidden /> Mis trámites
      </Link>
      {!t ? (
        <Skeleton className="h-96 w-full" />
      ) : (
        <FichaTramite
          tramite={t}
          accionesDocumento={(r) => {
            const estado = r.documento?.estado
            if (!recibeDocumentos || (estado && estado !== 'rechazado' && estado !== 'vencido')) return null
            return <SubirDocumento folio={folio} clave={r.clave} nombre={r.nombre} reemplazo={!!estado} onSubido={actualizar} />
          }}
        >
          {['por_pagar', 'pagado', 'por_autorizar', 'emitido'].includes(t.estado) && (
            <PanelPago folio={folio} puedePagar={t.estado === 'por_pagar'} cargoRetorno={id} onPagado={() => detalle.refetch()} />
          )}
          {t.estado === 'recibido' && (
            <DialogoMotivo
              disparador={<Button variant="outline">Cancelar trámite</Button>}
              titulo={`Cancelar ${t.folio}`}
              descripcion="El trámite se cierra y no se puede reabrir; puedes iniciar otro después."
              confirmar="Cancelar trámite"
              accion={alCancelar}
            />
          )}
        </FichaTramite>
      )}
    </div>
  )
}
