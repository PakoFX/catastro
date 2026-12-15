import { FileText } from 'lucide-react'

import { Button } from '@/components/ui/button'
import type { PagoTramiteOutput } from '@/lib/api/modelos'

/** Pago confirmado: descarga del recibo oficial firmado (dice si se canceló), o aviso mientras el worker lo emite. */
export function EnlaceRecibo({ folio, recibo }: { folio: string; recibo: PagoTramiteOutput['recibo'] }) {
  if (!recibo)
    return (
      // Misma altura que el botón que lo reemplaza.
      <p role="status" className="flex h-12 items-center text-sd text-muted-foreground">
        Generando tu recibo oficial…
      </p>
    )
  return (
    <Button variant="outline" className="h-auto min-h-12 self-start whitespace-normal" asChild>
      <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/recibos/${encodeURIComponent(recibo.folio)}/pdf`} download={`${recibo.folio}.pdf`}>
        <FileText aria-hidden /> Descargar recibo oficial (PDF)
        {recibo.cancelado && ' · cancelado'}
      </a>
    </Button>
  )
}
