import { Check } from 'lucide-react'

import type { EstadoPaso } from '@/lib/pasos-tramite'
import { cn } from '@/lib/utils'

const LEIDO: Record<EstadoPaso, string> = { hecho: 'completado', actual: 'paso actual', pendiente: 'pendiente' }

/**
 * Dónde va cada círculo: el primero y el último siempre al 12.5 % de cada orilla, tenga 3, 4 o 5 pasos. Así lo que va
 * debajo (el pago, el título) se alinea con un margen fijo y nada brinca cuando el trámite termina de cargar.
 */
const POSICION: Record<number, readonly string[]> = {
  3: ['left-[12.5%]', 'left-1/2', 'left-[87.5%]'],
  4: ['left-[12.5%]', 'left-[37.5%]', 'left-[62.5%]', 'left-[87.5%]'],
  5: ['left-[12.5%]', 'left-[31.25%]', 'left-1/2', 'left-[68.75%]', 'left-[87.5%]'],
}
// Cada paso ocupa el espacio que hay entre dos círculos.
const ANCHO: Record<number, string> = { 3: 'w-[37.5%]', 4: 'w-1/4', 5: 'w-[18.75%]' }

/**
 * Los pasos de un trámite unidos por una línea. Solo se ilumina el actual (círculo relleno, `aria-current="step"`);
 * los completados llevan palomita y los que faltan, su número atenuado (#1045). No depende solo del color: el lector de
 * pantalla oye «completado», «paso actual» o «pendiente». `deEste` = `undefined` mientras carga: solo la línea, con su
 * alto reservado (sin brincos).
 */
export function BarraPasos({ pasos, deEste, etiqueta = 'Avance del trámite' }: {
  pasos: readonly string[]
  deEste?: (n: number) => EstadoPaso
  etiqueta?: string
}) {
  const posiciones = POSICION[pasos.length] ?? POSICION[4]!
  return (
    <ol className="relative h-24 sm:h-20" aria-label={etiqueta} aria-busy={!deEste}>
      {/* La línea que une los círculos, del primero al último, detrás de ellos. */}
      <li aria-hidden className="absolute top-4 right-[12.5%] left-[12.5%] h-0.5 bg-border" />
      {deEste && pasos.map((p, n) => {
        const paso = deEste(n)
        return (
          <li
            key={`${n}-${p}`}
            aria-current={paso === 'actual' ? 'step' : undefined}
            className={cn(
              'absolute top-0 flex -translate-x-1/2 flex-col items-center gap-2 px-0.5 text-center text-xs sm:text-sd',
              posiciones[n], ANCHO[pasos.length] ?? 'w-1/4',
              paso === 'actual' ? 'font-semibold text-primary' : 'text-muted-foreground',
            )}
          >
            <span aria-hidden className={cn('grid size-8 shrink-0 place-items-center rounded-full border-2 bg-background text-sd font-bold',
              paso === 'actual' ? 'border-primary bg-primary text-primary-foreground ring-4 ring-primary/15' : 'border-border text-muted-foreground')}>
              {paso === 'hecho' ? <Check className="size-4" strokeWidth={3} /> : n + 1}
            </span>
            <span lang="es" className="min-w-0 leading-tight hyphens-auto">
              <span className="sr-only">Paso {n + 1}: </span>
              {p}
              <span className="sr-only"> ({LEIDO[paso]})</span>
            </span>
          </li>
        )
      })}
    </ol>
  )
}
