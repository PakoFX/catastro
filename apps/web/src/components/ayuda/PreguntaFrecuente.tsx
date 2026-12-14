import { ChevronDown } from 'lucide-react'
import type { ReactNode } from 'react'

/** Una pregunta que se abre con su respuesta (`<details>`): la usan la Ayuda del ciudadano y la del personal. */
export function PreguntaFrecuente({ id, pregunta, categoria, children }: { id?: string; pregunta: string; categoria?: string; children: ReactNode }) {
  return (
    <details
      id={id ? 'pregunta-' + id : undefined}
      data-categoria={categoria}
      className="group scroll-mt-24 rounded-lg border border-border bg-card shadow-sm transition-colors open:bg-card/95 open:ring-1 open:ring-border"
    >
      <summary className="grid cursor-pointer grid-cols-[auto_minmax(0,1fr)_auto] items-start gap-3 rounded-lg p-4 font-medium text-foreground transition-colors hover:text-primary focus:outline-none focus-visible:ring-2 focus-visible:ring-ring sm:p-5">
        <span aria-hidden className="flex size-7 items-center justify-center rounded-full bg-secondary text-sd font-bold text-secondary-foreground">
          ?
        </span>
        <span className="self-center text-b1 font-semibold text-foreground">{pregunta}</span>
        <ChevronDown aria-hidden className="mt-1 size-5 text-muted-foreground transition-transform duration-200 group-open:rotate-180" />
      </summary>
      <div className="border-t border-border/60 pt-3 pr-4 pb-5 pl-14 text-b1 text-muted-foreground sm:pr-5 sm:pl-15">{children}</div>
    </details>
  )
}
