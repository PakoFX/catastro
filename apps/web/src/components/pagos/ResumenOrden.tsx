import { Info } from 'lucide-react'
import type { ReactNode } from 'react'

import type { DesglosePredialPagoOutput, PagoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha, formatoPesos } from '@/lib/formato'

import { ExplicacionCobro } from './ExplicacionCobro'

function DetallePredial({ desglose }: { desglose: DesglosePredialPagoOutput }) {
  const ajustes: [string, string][] = [
    ['Recargos', desglose.recargos],
    ['Descuentos', desglose.descuentos],
    ['Abonos anteriores', desglose.abonos_anteriores],
  ]
  const filas: [string, string][] = [['Importe base', desglose.importe_base], ...ajustes.filter(([, importe]) => importe !== '0.00')]

  return (
    <dl className="mt-1 space-y-1 text-sd text-muted-foreground">
      {filas.map(([etiqueta, importe]) => (
        <div key={etiqueta} className="flex justify-between gap-3">
          <dt>{etiqueta}</dt>
          <dd className="whitespace-nowrap tabular-nums">{formatoPesos(importe)}</dd>
        </div>
      ))}
    </dl>
  )
}

/** Columna «Orden de pago» (prototipo Pago): datos, conceptos, total y la acción que se le pase. */
export function ResumenOrden({ folio, pago: p, children }: { folio: string; pago: PagoTramiteOutput; children?: ReactNode }) {
  const pagada = p.orden?.estado === 'pagada'
  return (
    <aside className="flex flex-col gap-3 rounded-xl border bg-card p-5 shadow-sm">
      <h2 className="text-sh1">Orden de pago</h2>
      <ExplicacionCobro texto={p.explicacion} />
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sd">
        <dt className="text-muted-foreground">Trámite</dt>
        <dd className="font-mono font-semibold">{folio}</dd>
        {/* Siempre la fila: al generar el cargo solo cambia el texto, no la altura. */}
        <dt className="text-muted-foreground">{pagada ? 'Pagado el' : 'Pagar antes de'}</dt>
        <dd className="font-semibold">
          {pagada
            ? (p.confirmacion?.completado_en ? formatoFecha(p.confirmacion.completado_en) : 'Fecha sin registro')
            : (p.orden ? formatoFecha(p.orden.fecha_limite) : '72 h al generar')}
        </dd>
      </dl>
      <dl className="flex flex-col gap-1 border-t pt-3">
        {p.conceptos.map((c, renglon) => (
          <div key={`${c.descripcion}-${renglon}`} className="grid grid-cols-[1fr_auto] gap-x-4">
            <dt>{c.descripcion}</dt>
            <dd className="whitespace-nowrap tabular-nums">{formatoPesos(c.monto)}</dd>
            {c.precio_por_lote && (
              <dd className="col-span-2 text-sd text-muted-foreground">{formatoPesos(c.precio_por_lote)} por lote</dd>
            )}
            {c.desglose_predial && (
              <dd className="col-span-2">
                <DetallePredial desglose={c.desglose_predial} />
              </dd>
            )}
          </div>
        ))}
        <div className="flex justify-between gap-4 border-t pt-2">
          <dt>Subtotal</dt>
          <dd className="whitespace-nowrap tabular-nums">{formatoPesos(p.subtotal)}</dd>
        </div>
        <div className="text-sd">
          <dt className="font-semibold">Impuestos</dt>
          <dd>
            <dl className="space-y-1">
              {p.impuestos.map((impuesto) => (
                <div key={impuesto.nombre} className="flex justify-between gap-3">
                  <dt>{impuesto.nombre}</dt>
                  <dd className="text-right tabular-nums">
                    {impuesto.monto == null ? `No aplica${impuesto.motivo ? ` (${impuesto.motivo})` : ''}` : formatoPesos(impuesto.monto)}
                  </dd>
                </div>
              ))}
            </dl>
          </dd>
        </div>
        <div className="flex justify-between gap-4 border-t pt-2 text-sh1 font-semibold">
          <dt>Total</dt>
          <dd>{formatoPesos(p.monto)}</dd>
        </div>
      </dl>
      {children}
      <p role="note" className="flex gap-2 rounded-md bg-warning-bg p-3 text-sd text-warning-fg">
        <Info className="mt-0.5 size-4 shrink-0" aria-hidden />
        Este pago es una prueba. No se hará ningún cargo real.
      </p>
    </aside>
  )
}
