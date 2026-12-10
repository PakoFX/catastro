import type { ReactNode } from 'react'

/** Título de pantalla del backoffice con descripción y acciones a la derecha. */
export function EncabezadoPagina({ titulo, descripcion, children }: { titulo: string; descripcion?: string; children?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-4">
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h1 font-normal">{titulo}</h1>
        {descripcion && <p className="max-w-4xl text-muted-foreground">{descripcion}</p>}
      </div>
      {children && <div className="flex flex-wrap gap-3">{children}</div>}
    </div>
  )
}
