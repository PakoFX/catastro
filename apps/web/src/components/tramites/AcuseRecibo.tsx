import { useQuery } from '@tanstack/react-query'
import { FileCheck, RotateCw } from 'lucide-react'
import { useState } from 'react'

import { Button } from '@/components/ui/button'
import { getEstadoAcuseQueryOptions, useReintentarAcuse } from '@/lib/api/endpoints/tramites/tramites'

/** Se pregunta cada 3 s durante 2 minutos. */
const ESPERA_MS = 2 * 60 * 1000

/**
 * RF-TRA-03: el acuse de recibo firmado de la solicitud. El worker lo emite al enviar el expediente a revisión.
 * #1140: se pregunta a la API en qué va (cada 3 s mientras se prepara, hasta 2 minutos), no por el PDF: si el trabajo
 * falla se dice y se ofrece «Reintentar», en vez de quedarse en «Preparando…». Listo o no, el botón ocupa lo mismo.
 */
export function AcuseRecibo({ folio }: { folio: string }) {
  // Desde cuándo se espera: «Reintentar» vuelve a contar los 2 minutos.
  const [desde, setDesde] = useState(() => Date.now())
  const acuse = useQuery({
    ...getEstadoAcuseQueryOptions(folio),
    retry: false,
    // Mientras se prepara, o si la consulta falló (puede ser la red), se vuelve a preguntar hasta que pasen los 2 minutos.
    refetchInterval: (q) => {
      const espera = q.state.status === 'error' || q.state.data?.data.estado === 'preparando'
      return espera && Math.max(q.state.dataUpdatedAt, q.state.errorUpdatedAt) - desde < ESPERA_MS ? 3000 : false
    },
  })
  const reintentar = useReintentarAcuse({ mutation: { onSuccess: () => { setDesde(Date.now()); void acuse.refetch() } } })
  const estado = acuse.data?.data.estado
  const listo = estado === 'listo'
  const vencio = Math.max(acuse.dataUpdatedAt, acuse.errorUpdatedAt) - desde >= ESPERA_MS
  // Qué salió mal; null mientras todo va bien. La consulta que falla sigue «Preparando…» hasta los 2 minutos.
  const aviso = acuse.isError
    ? (vencio ? 'No se pudo consultar el acuse de recibo.' : null)
    : estado === 'fallido'
      ? 'No se pudo preparar el acuse de recibo.'
      : estado === 'preparando' && vencio ? 'El acuse de recibo está tardando más de lo normal.' : null

  function otraVez() {
    if (estado === 'fallido') {
      reintentar.mutate({ folio })
      return
    }
    setDesde(Date.now())
    void acuse.refetch()
  }

  // Cero brincos: el aviso no agrega renglones (empujaría el pago y los recibos); el mismo botón pasa a «Reintentar».
  return (
    <div className="flex max-w-full flex-col items-start self-start">
      {listo ? (
        <Button className="h-auto min-h-12 max-w-full whitespace-normal" variant="outline" asChild>
          <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/acuse/pdf`} target="_blank" rel="noreferrer">
            <FileCheck aria-hidden /> Descargar acuse de recibo
            <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
          </a>
        </Button>
      ) : aviso ? (
        <Button className="h-auto min-h-12 max-w-full whitespace-normal" variant="outline" title={aviso}
          disabled={reintentar.isPending || acuse.isFetching} onClick={otraVez}>
          <RotateCw aria-hidden /> {reintentar.isPending ? 'Reintentando acuse de recibo…' : 'Reintentar acuse de recibo'}
          <span className="sr-only"> ({aviso})</span>
        </Button>
      ) : (
        <Button className="h-auto min-h-12 max-w-full whitespace-normal" variant="outline" disabled>
          <FileCheck aria-hidden /> {estado === 'sin_acuse' ? 'Sin acuse de recibo' : 'Preparando acuse de recibo…'}
        </Button>
      )}
      {/* Solo cuando hay algo que avisar: así no se suma a los demás avisos de la página. */}
      {(reintentar.isError || aviso) && (
        <span role="status" className="sr-only">
          {reintentar.isError ? 'No se pudo pedir otro intento. Intenta de nuevo.' : aviso}
        </span>
      )}
    </div>
  )
}
