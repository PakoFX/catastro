import { useQuery } from '@tanstack/react-query'
import { FileCheck } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { getPdfAcuseQueryOptions } from '@/lib/api/endpoints/tramites/tramites'

/** Cada 3 s durante 2 minutos. */
const INTENTOS = 40

/**
 * RF-TRA-03: el acuse de recibo firmado de la solicitud. El worker lo emite al enviar el expediente a revisión; mientras
 * tanto se pregunta cada 3 s (hasta 2 minutos). Listo o no, el botón ocupa lo mismo: sin brincos.
 */
export function AcuseRecibo({ folio }: { folio: string }) {
  const acuse = useQuery({
    ...getPdfAcuseQueryOptions(folio),
    retry: false,
    refetchInterval: (q) => (q.state.status === 'success' || q.state.errorUpdateCount >= INTENTOS ? false : 3000),
  })
  const listo = acuse.isSuccess
  // #864: los trámites anteriores al acuse no lo tienen; pasados los 2 minutos ya no se dice «Preparando…».
  const sinAcuse = !listo && acuse.errorUpdateCount >= INTENTOS

  return (
    <Button className="h-auto min-h-12 max-w-full self-start whitespace-normal" variant="outline" asChild={listo} disabled={!listo}>
      {listo ? (
        <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/acuse/pdf`} target="_blank" rel="noreferrer">
          <FileCheck aria-hidden /> Descargar acuse de recibo
          <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
        </a>
      ) : (
        <>
          <FileCheck aria-hidden /> {sinAcuse ? 'Sin acuse de recibo' : 'Preparando acuse de recibo…'}
        </>
      )}
    </Button>
  )
}
