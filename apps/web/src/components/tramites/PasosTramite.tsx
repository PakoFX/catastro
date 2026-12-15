import { Check } from 'lucide-react'

import { cn } from '@/lib/utils'

const PASOS = ['Datos del predio', 'Documentos', 'Pago', 'Emisión'] as const
const PASOS_ALTA = ['Datos y documentos', 'Pago', 'Visita y trazo', 'Autorización del plano'] as const

type Paso = 'hecho' | 'actual' | 'pendiente'
const LEIDO: Record<Paso, string> = { hecho: 'completado', actual: 'paso actual', pendiente: 'pendiente' }

/**
 * Barra de avance del trámite (prototipo Pago). #1045: cada paso dice si está completado (palomita), si es el actual
 * (resaltado, `aria-current="step"`) o si falta (atenuado y punteado), con su número; no depende solo del color, como
 * los pasos de la cuenta (`PasosCuenta`). Emitido, todos quedan completados.
 */
export function PasosTramite({ alta, estado, pasoPorPago }: { alta: boolean; estado?: string; pasoPorPago: boolean }) {
  const pasos = alta ? PASOS_ALTA : PASOS
  const i = estado === 'emitido' || estado === 'por_autorizar' && pasoPorPago
    ? 3
    : estado === 'pagado' ? (alta ? 2 : 3) : estado === 'por_pagar' ? (alta ? 1 : 2) : (alta ? 0 : 1)
  const deEste = (n: number): Paso => (estado === 'emitido' || n < i ? 'hecho' : n === i ? 'actual' : 'pendiente')
  return (
    <ol className="grid grid-cols-2 gap-2 sm:grid-cols-4" aria-label="Avance del trámite" aria-busy={estado === undefined}>
      {pasos.map((p, n) => {
        const paso = deEste(n)
        return (
          <li
            key={p}
            aria-current={estado && paso === 'actual' ? 'step' : undefined}
            className={cn(
              'flex min-w-0 items-center gap-2 rounded-sm border bg-card px-2 py-2 text-sd',
              !estado ? 'border-border' : paso === 'hecho' ? 'border-success-fg' : paso === 'actual' ? 'bg-primary/10 font-semibold inset-ring-2 inset-ring-primary border-primary' : 'border-dashed border-border text-muted-foreground',
            )}
          >
            <span aria-hidden className={cn('grid size-7 shrink-0 place-items-center rounded-full text-sd font-bold',
              !estado ? 'invisible' : paso === 'hecho' ? 'bg-success-bg text-success-fg' : paso === 'actual' ? 'bg-primary text-primary-foreground' : 'border border-border')}>
              {paso === 'hecho' ? <Check className="size-4" /> : n + 1}
            </span>
            <span className={cn('min-w-0 wrap-anywhere', !estado && 'invisible')}>
              <span className="sr-only">Paso {n + 1}: </span>
              {p}
              {estado && <span className="sr-only"> ({LEIDO[paso]})</span>}
            </span>
          </li>
        )
      })}
    </ol>
  )
}
