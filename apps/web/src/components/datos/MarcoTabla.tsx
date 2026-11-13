import type { ReactNode } from 'react'

/** Contenedor de tabla + pie (paginación) con borde redondeado del prototipo. */
export function MarcoTabla({ children }: { children: ReactNode }) {
  return <div className="overflow-hidden rounded-xl border bg-card shadow-sm">{children}</div>
}
