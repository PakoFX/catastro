import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { FichaTramite } from '@/components/tramites/FichaTramite'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { getDetalleQueryKey, getDetalleQueryOptions, getMisTramitesQueryKey, useCancelar } from '@/lib/api/endpoints/tramites/tramites'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-tramites/$folio')({
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios', 'tramite:solicitar:instrumento']),
  head: ({ params }) => ({ meta: [{ title: `${params.folio} · Catastro Coatzacoalcos` }] }),
  component: MiTramite,
})

function MiTramite() {
  const { folio } = Route.useParams()
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleQueryOptions(folio))
  const cancelar = useCancelar()
  const t = detalle.data?.data

  async function alCancelar() {
    const r = await cancelar.mutateAsync({ folio })
    queryClient.setQueryData(getDetalleQueryKey(folio), r)
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getMisTramitesQueryKey()[0]) })
    toast.success(`Trámite ${folio} cancelado`)
  }

  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
      <Link to="/mis-tramites" search={{ pagina: 1 }} className="flex items-center gap-1 text-sd font-semibold text-primary">
        <ArrowLeft className="size-4" aria-hidden /> Mis trámites
      </Link>
      {!t ? (
        <Skeleton className="h-96 w-full" />
      ) : (
        <FichaTramite tramite={t}>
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
