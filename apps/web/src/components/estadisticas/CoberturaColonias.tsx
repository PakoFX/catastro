import type { ReactNode } from 'react'

import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'

/** Color fijo por serie (orden del prototipo): nunca se reasigna al filtrar. */
const COLORES = ['bg-chart-1', 'bg-chart-2', 'bg-chart-3', 'bg-chart-4'] as const
const COLUMNAS = 'grid grid-cols-[minmax(0,9rem)_repeat(4,minmax(0,1fr))] gap-3'

const pct = (v: number) => `${Math.round(v)}%`

/**
 * RF-EST-01 (prototipo Estadísticas): una fila por colonia con una barra por servicio.
 * Cada barra lleva su porcentaje y su columna con encabezado: el color no es lo único que la identifica.
 */
export function CoberturaColonias({
  servicios,
  colonias,
  error,
}: {
  /** Hasta cuatro, en orden fijo. */
  servicios: string[]
  /** `undefined` = cargando. `porcentajes` en el orden de `servicios`. */
  colonias?: { id: string; colonia: string; porcentajes: number[] }[]
  /** Lo que va en lugar de la tabla si la consulta falló. */
  error?: ReactNode
}) {
  return (
    <section className="flex flex-col gap-4 rounded-xl border bg-card p-6 shadow-sm" aria-labelledby="cobertura">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="cobertura" className="text-sh1">
          Cobertura por colonia
        </h2>
        <ul className="flex flex-wrap gap-4 text-sd" aria-hidden>
          {servicios.map((s, i) => (
            <li key={s} className="flex items-center gap-1.5">
              <span className={cn('size-3 rounded-sm', COLORES[i])} />
              {s}
            </li>
          ))}
        </ul>
      </div>
      {error || (colonias?.length === 0 ? (
        <p className="flex min-h-56 items-center justify-center text-center text-muted-foreground">No hay predios con ese filtro.</p>
      ) : (
      // En teléfono se desplaza a lo ancho en vez de partir los nombres de los servicios; con tabIndex se alcanza con el teclado.
      <div
        tabIndex={0}
        role="region"
        aria-label="Cobertura de servicios por colonia"
        className="-mx-6 overflow-x-auto rounded-md px-6 outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50"
      >
      <table className="w-full min-w-[30rem] text-sd">
        <thead>
          <tr className={cn(COLUMNAS, 'text-xs font-bold text-muted-foreground')}>
            <th scope="col" className="text-left">
              Colonia
            </th>
            {servicios.map((s) => (
              <th key={s} scope="col" className="text-left leading-tight">
                {s}
              </th>
            ))}
          </tr>
        </thead>
        <tbody className="flex flex-col gap-3.5 pt-3">
          {colonias === undefined
            ? Array.from({ length: 6 }, (_, i) => (
                <tr key={i} className={COLUMNAS}>
                  <td colSpan={5}>
                    <Skeleton className="h-5 w-full" />
                  </td>
                </tr>
              ))
            : colonias.map((c) => (
                <tr key={c.id} className={cn(COLUMNAS, 'items-center')}>
                  <th scope="row" className="truncate text-left font-semibold" title={c.colonia}>
                    {c.colonia}
                  </th>
                  {servicios.map((s, i) => (
                    <td key={s} className="flex items-center gap-2">
                      <span className="hidden h-2.5 flex-1 overflow-hidden rounded-full bg-muted sm:block" aria-hidden>
                        <span className={cn('block h-full rounded-r-sm', COLORES[i])} style={{ width: `${c.porcentajes[i] ?? 0}%` }} />
                      </span>
                      <span className="w-10 text-right tabular-nums">{pct(c.porcentajes[i] ?? 0)}</span>
                    </td>
                  ))}
                </tr>
              ))}
        </tbody>
      </table>
      </div>
      ))}
    </section>
  )
}
