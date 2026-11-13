import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'

import { FichaTramite } from '@/components/tramites/FichaTramite'
import { Skeleton } from '@/components/ui/skeleton'
import { getDetalleQueryOptions } from '@/lib/api/endpoints/tramites/tramites'

export const Route = createFileRoute('/personal/bandeja/$folio')({
  head: ({ params }) => ({ meta: [{ title: `${params.folio} · Backoffice Catastro` }] }),
  component: TramiteBandeja,
})

// ponytail: solo consulta; observar/aprobar/rechazar llegan con la revisión de documentos.
function TramiteBandeja() {
  const { folio } = Route.useParams()
  const t = useQuery(getDetalleQueryOptions(folio)).data?.data
  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6">
      <Link to="/personal/bandeja" className="flex items-center gap-1 text-sd font-semibold text-primary">
        <ArrowLeft className="size-4" aria-hidden /> Bandeja de trámites
      </Link>
      {t ? <FichaTramite tramite={t} /> : <Skeleton className="h-96 w-full" />}
    </div>
  )
}
