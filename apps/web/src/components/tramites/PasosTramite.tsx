import { Check } from 'lucide-react'

import { cn } from '@/lib/utils'

const PASOS = ['Datos del predio', 'Documentos', 'Pago', 'Emisión'] as const
const PASOS_ALTA = ['Datos y documentos', 'Pago', 'Visita y trazo', 'Autorización del plano'] as const
const PASOS_PREDIAL = ['Bimestres', 'Pago', 'Recibo'] as const

type Paso = 'hecho' | 'actual' | 'pendiente'
const LEIDO: Record<Paso, string> = { hecho: 'completado', actual: 'paso actual', pendiente: 'pendiente' }

/**
 * Barra de avance del trámite (prototipo Pago). Solo se ilumina el paso actual (círculo relleno, `aria-current="step"`);
 * los completados llevan una palomita discreta y los que faltan, su número atenuado (#1045, anotación de Kat). Una línea
 * une los pasos. No depende solo del color: el lector de pantalla oye «completado», «paso actual» o «pendiente».
 * Emitido, todos quedan completados.
 */
export function PasosTramite({ alta, predial = false, estado, pasoPorPago }: { alta: boolean; predial?: boolean; estado?: string; pasoPorPago: boolean }) {
  const pasos = predial ? PASOS_PREDIAL : alta ? PASOS_ALTA : PASOS
  const i = predial
    ? (estado === 'emitido' || estado === 'pagado' ? 2 : 1)
    : estado === 'emitido' || estado === 'por_autorizar' && pasoPorPago
      ? 3
      : estado === 'pagado' ? (alta ? 2 : 3) : estado === 'por_pagar' ? (alta ? 1 : 2) : (alta ? 0 : 1)
  const terminado = estado === 'emitido' || (predial && estado === 'pagado')
  const deEste = (n: number): Paso => (terminado || n < i ? 'hecho' : n === i ? 'actual' : 'pendiente')
  return (
    <ol className={cn('grid gap-1 sm:gap-2', predial ? 'grid-cols-3' : 'grid-cols-4')} aria-label="Avance del trámite" aria-busy={estado === undefined}>
      {pasos.map((p, n) => {
        const paso = deEste(n)
        return (
          <li
            key={p}
            aria-current={estado && paso === 'actual' ? 'step' : undefined}
            className={cn(
              'relative flex min-w-0 flex-col items-center gap-2 text-center text-sd',
              // La línea que une con el paso anterior, detrás de los círculos.
              n > 0 && 'before:absolute before:top-4 before:right-1/2 before:h-0.5 before:w-full before:bg-border',
              !estado ? '' : paso === 'actual' ? 'font-semibold text-primary' : 'text-muted-foreground',
            )}
          >
            <span aria-hidden className={cn('relative grid size-8 shrink-0 place-items-center rounded-full border-2 bg-background text-sd font-bold',
              !estado ? 'border-border'
                : paso === 'actual' ? 'border-primary bg-primary text-primary-foreground ring-4 ring-primary/15'
                  : 'border-border text-muted-foreground')}>
              {!estado ? null : paso === 'hecho' ? <Check className="size-4" strokeWidth={3} /> : n + 1}
            </span>
            <span className={cn('min-w-0 leading-tight wrap-anywhere', !estado && 'invisible')}>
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
