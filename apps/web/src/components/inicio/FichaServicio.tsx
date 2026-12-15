import type { LucideIcon } from 'lucide-react'
import type { ReactNode } from 'react'

/** Tarjeta de un trámite en la portada: icono, título, descripción, el botón para iniciarlo (#1073) y el enlace a su ficha. */
export function FichaServicio({ titulo, descripcion, icono: Icono, children, accion, enlace }: {
  titulo: string
  descripcion: string
  icono: LucideIcon
  children: ReactNode
  /** El botón «Iniciar trámite», o nada si quien la ve no puede iniciarlo. */
  accion?: ReactNode
  enlace: ReactNode
}) {
  return (
    <article className="flex flex-col gap-4 rounded-2xl border bg-card p-6 text-card-foreground shadow-sm transition-shadow hover:shadow-md motion-reduce:transition-none sm:p-8">
      <span className="grid size-12 shrink-0 place-items-center rounded-full bg-primary text-primary-foreground">
        <Icono aria-hidden className="size-6" strokeWidth={1.75} />
      </span>
      <h4 className="text-xl leading-tight font-bold">{titulo}</h4>
      <p className="flex-1 leading-relaxed text-muted-foreground">{descripcion}</p>
      {children}
      {accion}
      <div className="text-cta font-semibold text-primary [&_a]:rounded-sm [&_a]:underline-offset-4 [&_a]:hover:underline [&_a]:focus-visible:outline-2 [&_a]:focus-visible:outline-offset-2 [&_a]:focus-visible:outline-ring">
        {enlace}
      </div>
    </article>
  )
}
