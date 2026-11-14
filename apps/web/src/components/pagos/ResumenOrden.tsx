import { Info } from 'lucide-react'
import type { ReactNode } from 'react'

import type { PagoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha, formatoPesos } from '@/lib/formato'

/** Columna «Orden de pago» (prototipo Pago): datos, conceptos, total y la acción que se le pase. */
export function ResumenOrden({ folio, pago: p, children }: { folio: string; pago: PagoTramiteOutput; children?: ReactNode }) {
  return (
    <aside className="flex flex-col gap-3 rounded-xl border bg-card p-5 shadow-sm">
      <h2 className="text-sh1">Orden de pago</h2>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sd">
        <dt className="text-muted-foreground">Trámite</dt>
        <dd className="font-mono font-semibold">{folio}</dd>
        {/* Siempre la fila: al generar el cargo solo cambia el texto, no la altura. */}
        <dt className="text-muted-foreground">Pagar antes de</dt>
        <dd className="font-semibold">{p.orden ? formatoFecha(p.orden.fecha_limite) : '72 h al generar'}</dd>
      </dl>
      <dl className="flex flex-col gap-1 border-t pt-3">
        {p.conceptos.map((c) => (
          <div key={c.descripcion} className="flex justify-between gap-4">
            <dt>{c.descripcion}</dt>
            <dd>{formatoPesos(c.monto)}</dd>
          </div>
        ))}
        <div className="flex justify-between gap-4 border-t pt-2 text-h3 font-semibold">
          <dt>Total</dt>
          <dd>{formatoPesos(p.monto)}</dd>
        </div>
      </dl>
      {children}
      <p role="note" className="flex gap-2 rounded-md bg-warning-bg p-3 text-sd text-warning-fg">
        <Info className="mt-0.5 size-4 shrink-0" aria-hidden />
        Ambiente de pruebas: cargos simulados en el sandbox de Openpay.
      </p>
    </aside>
  )
}
