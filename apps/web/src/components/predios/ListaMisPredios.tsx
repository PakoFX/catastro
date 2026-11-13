import { Chip } from '@/components/datos/Chip'
import { Skeleton } from '@/components/ui/skeleton'
import type { MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'
import { cn } from '@/lib/utils'

/** Lista seleccionable de predios; es la vía de teclado y lector de pantalla equivalente al mapa. */
export function ListaMisPredios({
  predios,
  seleccionado,
  onSeleccionar,
}: {
  predios?: MiPredioOutput[]
  seleccionado?: string
  onSeleccionar: (uuid: string) => void
}) {
  if (!predios) return <Skeleton className="h-40 w-full" />
  if (predios.length === 0)
    return (
      <p className="rounded-md border border-dashed border-border p-6 text-center text-b1 text-muted-foreground">
        Aún no tienes predios vinculados. Usa «Vincular predio» con tu CURP o RFC y el folio de tu último recibo predial.
      </p>
    )

  return (
    <ul className="flex flex-col gap-2">
      {predios.map((p) => (
        <li key={p.uuid}>
          <button
            type="button"
            aria-pressed={p.uuid === seleccionado}
            onClick={() => onSeleccionar(p.uuid)}
            className={cn(
              'flex w-full flex-col gap-1 rounded-md border border-border bg-background p-4 text-left hover:bg-muted',
              'focus-visible:outline-2 focus-visible:outline-primary aria-pressed:border-primary aria-pressed:shadow-[inset_4px_0_0_var(--primary)]',
            )}
          >
            <span className="flex items-start justify-between gap-2">
              <span className="text-b1 font-semibold">
                {p.calle_frente ?? 'Sin calle'} {p.numero_postal}
              </span>
              <Chip tono={p.al_corriente ? 'exito' : 'aviso'} tamano="chico">
                {p.al_corriente ? 'Al corriente' : 'Con adeudo'}
              </Chip>
            </span>
            <span className="text-sd text-muted-foreground">{p.colonia}</span>
            <span className="font-mono text-sd">{formatoClave(p.clave)}</span>
          </button>
        </li>
      ))}
    </ul>
  )
}
