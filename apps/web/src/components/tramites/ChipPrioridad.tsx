import { Chip } from '@/components/datos/Chip'
import { PRIORIDADES } from '@/lib/tramites'

/** #927: «Urgente» o «Alta», según la prioridad que calcula la API; la normal no lleva chip. */
export function ChipPrioridad({ prioridad }: { prioridad?: string | null }) {
  const p = prioridad ? PRIORIDADES[prioridad] : undefined
  return p ? <Chip tono={p.tono} tamano="chico">{p.etiqueta}</Chip> : null
}
