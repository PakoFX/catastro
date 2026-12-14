import { useId } from 'react'

import { Skeleton } from '@/components/ui/skeleton'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import type { MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDireccion } from '@/lib/formato'
import { cn } from '@/lib/utils'

/** Lista seleccionable de predios; es la vía de teclado y lector de pantalla equivalente al mapa. */
export function ListaMisPredios({
  predios,
  seleccionado,
  puedeAgregar,
  claseEtiqueta,
  onSeleccionar,
}: {
  predios?: MiPredioOutput[]
  seleccionado?: string
  puedeAgregar: boolean
  claseEtiqueta?: string
  onSeleccionar: (uuid: string) => void
}) {
  const id = useId()
  if (!predios) return <Skeleton className="h-12 w-full" />
  if (predios.length === 0)
    return (
      <p className="rounded-md border border-dashed border-border p-6 text-center text-b1 text-muted-foreground">
        Aún no tienes predios vinculados.
        {puedeAgregar && ' Abre «Agregar predios» sobre el mapa y elige la opción que corresponda a tu caso.'}
      </p>
    )

  const actual = predios.find((p) => p.uuid === seleccionado)
  return (
    <div className="grid min-w-0 gap-1.5">
      <label htmlFor={id} className={cn('text-sm font-semibold', claseEtiqueta)}>Predio</label>
      <Select value={actual?.uuid ?? ''} onValueChange={onSeleccionar}>
        <SelectTrigger id={id} className="w-full min-w-0 text-sm">
          <SelectValue placeholder="Selecciona un predio">
            {actual && <span className="truncate">{formatoDireccion(actual, { incluirColonia: false })}</span>}
          </SelectValue>
        </SelectTrigger>
        <SelectContent position="popper" align="start" className="w-(--radix-select-trigger-width) min-w-0">
          {predios.map((p) => (
            <SelectItem key={p.uuid} value={p.uuid} textValue={formatoDireccion(p, { incluirColonia: false })} className="py-2">
              <span className="grid min-w-0 gap-0.5">
                <span className="truncate font-semibold">{formatoDireccion(p, { incluirColonia: false })}</span>
                <span className="truncate text-xs text-muted-foreground">
                  {[p.colonia, formatoClave(p.clave)].filter(Boolean).join(' · ')}
                </span>
              </span>
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </div>
  )
}
