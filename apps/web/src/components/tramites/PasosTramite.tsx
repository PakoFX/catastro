import { cn } from '@/lib/utils'

const PASOS = ['Datos del predio', 'Documentos', 'Pago', 'Emisión'] as const
const PASOS_ALTA = ['Datos y documentos', 'Pago', 'Visita y trazo', 'Autorización del plano'] as const

/** Barra de avance del trámite (prototipo Pago): los pasos hasta `actual` van marcados. */
export function PasosTramite({ alta, estado, pasoPorPago }: { alta: boolean; estado?: string; pasoPorPago: boolean }) {
  const pasos = alta ? PASOS_ALTA : PASOS
  const i = estado === 'emitido' || estado === 'por_autorizar' && pasoPorPago
    ? 3
    : estado === 'pagado' ? (alta ? 2 : 3) : estado === 'por_pagar' ? (alta ? 1 : 2) : (alta ? 0 : 1)
  return (
    <ol className="grid grid-cols-2 gap-2 sm:grid-cols-4" aria-label="Avance del trámite" aria-busy={estado === undefined}>
      {pasos.map((p, n) => (
        <li
          key={p}
          aria-current={estado && n === i ? 'step' : undefined}
          className={cn(
            'rounded-sm border border-border border-t-4 bg-card px-2 py-2 text-center text-sd',
            estado && n <= i ? 'border-primary font-semibold' : 'border-muted text-muted-foreground',
          )}
        >
          <span className={cn(!estado && 'invisible')}>{p}</span>
        </li>
      ))}
    </ol>
  )
}
