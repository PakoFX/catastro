import { CircleCheck, RefreshCw } from 'lucide-react'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import type { PagoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha, formatoPesos } from '@/lib/formato'

import { EnlaceRecibo } from './EnlaceRecibo'
import { NOMBRES_METODOS_PAGO } from './metodosPago'

export function PagoConfirmado({
  folio, pago, recibo, reciboEnLista = false, esperaAgotada, onVolverAConsultar, children,
}: {
  folio: string
  pago: PagoTramiteOutput
  recibo: PagoTramiteOutput['recibo']
  reciboEnLista?: boolean
  esperaAgotada: boolean
  onVolverAConsultar: () => void
  children?: ReactNode
}) {
  const confirmacion = pago.confirmacion
  return (
    <>
      <div data-slot="pago-confirmado" className="space-y-3 rounded-md bg-success-bg p-4 text-success-fg">
        <p role="status" className="flex items-center gap-2 font-semibold">
          <CircleCheck aria-hidden className="size-5 shrink-0" /> Pago confirmado
        </p>
        <dl className="grid gap-x-4 gap-y-2 text-sd sm:grid-cols-2">
          <div className="min-w-0 sm:col-span-2">
            <dt>Concepto</dt>
            <dd className="font-semibold">{pago.conceptos.map(({ descripcion }) => descripcion).join(', ')}</dd>
          </div>
          <div>
            <dt>Monto pagado</dt>
            <dd className="font-semibold">{formatoPesos(confirmacion?.monto ?? pago.monto)}</dd>
          </div>
          <div>
            <dt>Forma de pago</dt>
            <dd className="font-semibold">{confirmacion ? NOMBRES_METODOS_PAGO[confirmacion.metodo] : 'Sin registro'}</dd>
          </div>
          <div>
            <dt>Fecha y hora del pago</dt>
            <dd className="font-semibold">{confirmacion?.completado_en ? formatoFecha(confirmacion.completado_en) : 'Sin registro'}</dd>
          </div>
          <div>
            <dt>Folio del recibo</dt>
            <dd className="font-semibold">{recibo?.folio ?? 'Por emitir'}{recibo?.cancelado && ' · cancelado'}</dd>
          </div>
        </dl>
        {children}
      </div>
      {esperaAgotada && !recibo ? (
        <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
          <p role="status" className="text-sd text-muted-foreground">Tu pago ya quedó. El recibo está tardando.</p>
          <Button variant="outline" onClick={onVolverAConsultar}>
            <RefreshCw aria-hidden /> Volver a consultar
          </Button>
        </div>
      ) : !reciboEnLista && <EnlaceRecibo folio={folio} recibo={recibo} />}
    </>
  )
}
