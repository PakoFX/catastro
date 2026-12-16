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
  const tarda = estado === 'preparando' && vencio
  const aviso = acuse.isError
    ? (vencio ? 'No se pudo consultar el acuse de recibo.' : null)
    : estado === 'fallido'
      ? 'No se pudo preparar el acuse de recibo.'
      : tarda ? 'El acuse de recibo está tardando más de lo normal.' : null

  function otraVez() {
    if (estado === 'fallido') {
      reintentar.mutate({ folio })
      return
    }
    setDesde(Date.now())
    void acuse.refetch()
  }

  return (
    <div className="flex max-w-full flex-col items-start gap-2 self-start">
      <Button className="h-auto min-h-12 max-w-full whitespace-normal" variant="outline" asChild={listo} disabled={!listo}>
        {listo ? (
          <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/acuse/pdf`} target="_blank" rel="noreferrer">
            <FileCheck aria-hidden /> Descargar acuse de recibo
            <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
          </a>
        ) : (
          <>
            <FileCheck aria-hidden /> {estado === 'sin_acuse' ? 'Sin acuse de recibo' : 'Preparando acuse de recibo…'}
          </>
        )}
      </Button>
      {aviso && (
        <div role="alert" className="flex flex-wrap items-center gap-2 text-sd text-muted-foreground">
          <span className={tarda ? undefined : 'text-destructive'}>{aviso}</span>
          <Button variant="link" className="h-auto p-0" disabled={reintentar.isPending || acuse.isFetching} onClick={otraVez}>
            <RotateCw aria-hidden /> {reintentar.isPending ? 'Reintentando…' : 'Reintentar'}
          </Button>
        </div>
      )}
      {reintentar.isError && <p role="alert" className="text-sd text-destructive">No se pudo pedir otro intento. Intenta de nuevo.</p>}
    </div>
  )
}
