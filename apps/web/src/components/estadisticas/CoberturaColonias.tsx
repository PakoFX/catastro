import { type ReactNode, useState } from 'react'

import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'

/** Color fijo por serie (orden del prototipo): nunca se reasigna al filtrar. */
const COLORES = ['bg-chart-1', 'bg-chart-2', 'bg-chart-3', 'bg-chart-4'] as const
// En teléfono la colonia va en su propio renglón y los cuatro servicios abajo, sin desplazar a lo ancho.
const COLUMNAS = 'grid grid-cols-4 gap-x-3 gap-y-1 sm:grid-cols-[minmax(0,9rem)_repeat(4,minmax(0,1fr))] sm:gap-y-3'
/** Unas 200 colonias hacían una página de más de 9,000 px en el teléfono: se muestran estas y el resto a pedido. */
const PRIMERAS = 20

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
  const [todas, setTodas] = useState(false)
  const visibles = colonias && !todas ? colonias.slice(0, PRIMERAS) : colonias
  const restantes = (colonias?.length ?? 0) - (visibles?.length ?? 0)
  return (
    <section className="flex flex-col gap-4 rounded-xl border bg-card p-4 shadow-sm sm:p-6" aria-labelledby="cobertura">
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
      <div role="region" aria-label="Cobertura de servicios por colonia">
      <table className="w-full text-sd">
        <thead>
          {/* En teléfono cada fila ya dice sus servicios: el encabezado solo queda para lectores de pantalla. */}
          <tr className={cn(COLUMNAS, 'text-xs font-bold text-muted-foreground max-sm:sr-only')}>
            <th scope="col" className="col-span-4 text-left sm:col-span-1">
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
            : visibles!.map((c) => (
                <tr key={c.id} className={cn(COLUMNAS, 'items-center border-b pb-2 last:border-b-0 sm:border-b-0 sm:pb-0')}>
                  <th scope="row" className="col-span-4 truncate text-left font-semibold sm:col-span-1" title={c.colonia}>
                    {c.colonia}
                  </th>
                  {servicios.map((s, i) => (
                    <td key={s} className="flex min-w-0 flex-col sm:flex-row sm:items-center sm:gap-2">
                      {/* En teléfono, el nombre del servicio arriba de su porcentaje: el encabezado queda lejos al desplazar. */}
                      <span className="text-xs leading-tight text-muted-foreground sm:sr-only">{s}</span>
                      <span className="hidden h-2.5 flex-1 overflow-hidden rounded-full bg-muted sm:block" aria-hidden>
                        <span className={cn('block h-full rounded-r-sm', COLORES[i])} style={{ width: `${c.porcentajes[i] ?? 0}%` }} />
                      </span>
                      <span className="w-10 tabular-nums sm:text-right">
                        {pct(c.porcentajes[i] ?? 0)}
                      </span>
                    </td>
                  ))}
                </tr>
              ))}
        </tbody>
      </table>
      {restantes > 0 && (
        <Button variant="outline" className="mt-4 w-full sm:w-auto" onClick={() => setTodas(true)}>
          Ver las {restantes.toLocaleString('es-MX')} colonias restantes
        </Button>
      )}
      </div>
      ))}
    </section>
  )
}
