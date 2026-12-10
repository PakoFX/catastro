import { cn } from '@/lib/utils'

const PASOS = ['Datos del predio', 'Documentos', 'Pago', 'Emisión'] as const

/** Barra de avance del trámite (prototipo Pago): los pasos hasta `actual` van marcados. */
export function PasosTramite({ actual }: { actual: (typeof PASOS)[number] }) {
  const i = PASOS.indexOf(actual)
  return (
    <ol className="grid grid-cols-2 gap-2 sm:grid-cols-4" aria-label="Avance del trámite">
      {PASOS.map((p, n) => (
        <li
          key={p}
          aria-current={n === i ? 'step' : undefined}
          className={cn(
            'rounded-sm border border-border border-t-4 bg-card px-2 py-2 text-center text-sd',
            n <= i ? 'border-primary font-semibold' : 'border-muted text-muted-foreground',
          )}
        >
          {p}
        </li>
      ))}
    </ol>
  )
}
