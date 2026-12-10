import { Chip } from '@/components/datos/Chip'
import type { CargoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha, formatoPesos } from '@/lib/formato'

const METODOS: Record<string, string> = { bank_account: 'Transferencia SPEI', store: 'Pago en tienda', card: 'Tarjeta' }
const ESTADOS: Record<string, { etiqueta: string; tono: 'info' | 'exito' | 'error' | 'aviso' }> = {
  in_progress: { etiqueta: 'Esperando pago', tono: 'aviso' },
  charge_pending: { etiqueta: 'Por autorizar', tono: 'aviso' },
  completed: { etiqueta: 'Pagado', tono: 'exito' },
  failed: { etiqueta: 'Falló', tono: 'error' },
  cancelled: { etiqueta: 'Cancelado', tono: 'error' },
  refunded: { etiqueta: 'Reembolsado', tono: 'info' },
}

/** Cómo completar un intento de pago: CLABE para SPEI, referencia y código de barras para tienda. */
export function InstruccionesCargo({ cargo: c, fechaLimite }: { cargo: CargoTramiteOutput; fechaLimite?: string }) {
  const estado = ESTADOS[c.estado] ?? { etiqueta: c.estado, tono: 'info' as const }
  return (
    <div className="flex flex-col gap-2 rounded-md border border-border bg-card p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="font-semibold">{METODOS[c.metodo] ?? c.metodo}</p>
        <Chip tono={estado.tono} tamano="chico">
          {estado.etiqueta}
        </Chip>
      </div>
      {c.estado === 'in_progress' && c.referencia && (
        <dl className="grid gap-1 text-sd sm:grid-cols-[auto_1fr] sm:gap-x-4">
          <dt className="text-muted-foreground">{c.metodo === 'bank_account' ? 'CLABE' : 'Referencia'}</dt>
          <dd className="font-mono text-b1 font-semibold break-all">{c.referencia}</dd>
          <dt className="text-muted-foreground">Monto exacto</dt>
          <dd className="font-semibold">{formatoPesos(c.monto)}</dd>
          {fechaLimite && (
            <>
              <dt className="text-muted-foreground">Paga antes de</dt>
              <dd>{formatoFecha(fechaLimite)}</dd>
            </>
          )}
        </dl>
      )}
      {c.estado === 'in_progress' && c.url_comprobante && (
        <a href={c.url_comprobante} target="_blank" rel="noreferrer" className="text-sd font-semibold text-primary underline">
          Ver código de barras<span className="sr-only"> (se abre en otra pestaña)</span>
        </a>
      )}
      <p className="text-xs text-muted-foreground">Ambiente de pruebas de Openpay (sandbox): no se cobra dinero real.</p>
    </div>
  )
}
