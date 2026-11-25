import { FileText } from 'lucide-react'

import { Button } from '@/components/ui/button'
import type { PagoTramiteOutput } from '@/lib/api/modelos'

/** Pago confirmado: descarga del recibo oficial firmado (dice si Caja lo canceló), o aviso mientras el worker lo emite. */
export function EnlaceRecibo({ folio, recibo }: { folio: string; recibo: PagoTramiteOutput['recibo'] }) {
  if (!recibo)
    return (
      // Misma altura que el botón que lo reemplaza.
      <p role="status" className="flex h-12 items-center text-sd text-muted-foreground">
        Generando tu recibo oficial…
      </p>
    )
  return (
    <Button variant="outline" asChild>
      <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/recibo`} target="_blank" rel="noreferrer">
        <FileText aria-hidden /> Recibo oficial {recibo.folio}
        {recibo.cancelado && ' · cancelado'}
        <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
      </a>
    </Button>
  )
}
