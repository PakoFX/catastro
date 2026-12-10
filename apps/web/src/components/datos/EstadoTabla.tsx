import type { ReactNode } from 'react'

import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'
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
export function FilaMensaje({ columnas, error, children }: { columnas: number; error?: boolean; children: ReactNode }) {
  return (
    <TableRow className="hover:bg-transparent">
      <TableCell colSpan={columnas} className={cn('whitespace-normal py-12 text-center', error ? 'text-destructive' : 'text-muted-foreground')}>
        {error ? <span role="alert">{children}</span> : children}
      </TableCell>
    </TableRow>
  )
}
