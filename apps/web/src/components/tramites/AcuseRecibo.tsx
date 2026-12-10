import { useQuery } from '@tanstack/react-query'
import { FileCheck } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { getPdfAcuseQueryOptions } from '@/lib/api/endpoints/tramites/tramites'

/**
 * RF-TRA-03: el acuse de recibo firmado de la solicitud. El worker lo emite al pedir el trámite; mientras
 * tanto se pregunta cada 3 s (hasta 2 minutos). Listo o no, el botón ocupa lo mismo: sin brincos.
 */
export function AcuseRecibo({ folio }: { folio: string }) {
  const listo = useQuery({
    ...getPdfAcuseQueryOptions(folio),
    retry: false,
    refetchInterval: (q) => (q.state.status === 'success' || q.state.errorUpdateCount >= 40 ? false : 3000),
  }).isSuccess

  return (
    <Button variant="outline" asChild={listo} disabled={!listo}>
      {listo ? (
        <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/acuse/pdf`} target="_blank" rel="noreferrer">
          <FileCheck aria-hidden /> Descargar acuse de recibo
          <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
        </a>
      ) : (
        <>
          <FileCheck aria-hidden /> Preparando acuse de recibo…
        </>
      )}
    </Button>
  )
}
