import type { ReactNode } from 'react'

import { Skeleton } from '@/components/ui/skeleton'
import { TableCell, TableRow } from '@/components/ui/table'

/** Filas de carga con la misma altura que las reales (sin brincos al llegar los datos). */
export function FilasCargando({ columnas, filas = 8 }: { columnas: number; filas?: number }) {
  return Array.from({ length: filas }, (_, i) => (
    <TableRow key={i} aria-hidden>
      {Array.from({ length: columnas }, (_, j) => (
        <TableCell key={j}>
          <Skeleton className="h-5 w-full max-w-40" />
        </TableCell>
      ))}
    </TableRow>
  ))
}

/** Una sola fila a todo lo ancho para "sin resultados" o un error. */
export function FilaMensaje({ columnas, children }: { columnas: number; children: ReactNode }) {
  return (
    <TableRow className="hover:bg-transparent">
      <TableCell colSpan={columnas} className="whitespace-normal py-12 text-center text-muted-foreground">
        {children}
      </TableCell>
    </TableRow>
  )
}
