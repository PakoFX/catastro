import { CircleCheck, RefreshCw } from 'lucide-react'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import type { PagoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha, formatoPesos } from '@/lib/formato'

import { EnlaceRecibo } from './EnlaceRecibo'
import { NOMBRES_METODOS_PAGO } from './metodosPago'

export function PagoConfirmado({
  folio, pago, recibo, reciboEnLista = false, reciboPrincipal = false, esperaAgotada, onVolverAConsultar, children,
}: {
  folio: string
  pago: PagoTramiteOutput
  recibo: PagoTramiteOutput['recibo']
  reciboEnLista?: boolean
  reciboPrincipal?: boolean
  esperaAgotada: boolean
  onVolverAConsultar: () => void
  children?: ReactNode
}) {
  const confirmacion = pago.confirmacion
  return (
    <div className="overflow-hidden rounded-xl border bg-card shadow-sm">
      <div data-slot="pago-confirmado">
        <div className="flex items-center gap-2 border-b bg-success-bg px-5 py-3 text-success-fg">
          <CircleCheck aria-hidden className="size-5 shrink-0" />
          <p role="status" className="font-semibold">Pago confirmado</p>
        </div>
        <div className="space-y-4 p-5">
          <dl className="grid gap-x-6 gap-y-3 text-sd sm:grid-cols-2">
            <div className="min-w-0 sm:col-span-2">
              <dt className="text-muted-foreground">Concepto</dt>
              <dd className="font-semibold text-foreground">{pago.conceptos.map(({ descripcion }) => descripcion).join(', ')}</dd>
            </div>
            <div>
              <dt className="text-muted-foreground">Monto pagado</dt>
              <dd className="font-semibold tabular-nums text-foreground">{formatoPesos(confirmacion?.monto ?? pago.monto)}</dd>
            </div>
            <div>
              <dt className="text-muted-foreground">Forma de pago</dt>
              <dd className="font-semibold text-foreground">{confirmacion ? NOMBRES_METODOS_PAGO[confirmacion.metodo] : 'Sin registro'}</dd>
            </div>
            <div>
              <dt className="text-muted-foreground">Fecha y hora del pago</dt>
              <dd className="font-semibold text-foreground">{confirmacion?.completado_en ? formatoFecha(confirmacion.completado_en) : 'Sin registro'}</dd>
            </div>
            <div>
              <dt className="text-muted-foreground">Folio del recibo</dt>
              <dd className="font-mono font-semibold text-foreground">{recibo?.folio ?? 'Por emitir'}{recibo?.cancelado && ' · cancelado'}</dd>
            </div>
          </dl>
          {children}
        </div>
      </div>
      {!reciboEnLista && (
        <div className="border-t px-5 py-4">
          {esperaAgotada && !recibo ? (
            <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
              <p role="status" className="text-sd text-muted-foreground">Tu pago ya quedó. El recibo está tardando.</p>
              <Button variant="outline" onClick={onVolverAConsultar}>
                <RefreshCw aria-hidden /> Volver a consultar
              </Button>
            </div>
          ) : (
            <EnlaceRecibo folio={folio} recibo={recibo} variante={reciboPrincipal ? 'default' : 'outline'} />
          )}
        </div>
      )}
    </div>
  )
}
