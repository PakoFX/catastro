import type { ComponentProps } from 'react'

import type { Chip } from '@/components/datos/Chip'

type Tono = ComponentProps<typeof Chip>['tono']

export const ESTADOS_OT: Record<string, { etiqueta: string; tono: Tono }> = {
  abierta: { etiqueta: 'Abierta', tono: 'info' },
  en_trazo: { etiqueta: 'Borrador', tono: 'aviso' },
  por_autorizar: { etiqueta: 'Por autorizar', tono: 'info' },
  cerrada: { etiqueta: 'Autorizada', tono: 'exito' },
  cancelada: { etiqueta: 'Cancelada', tono: 'neutro' },
}

export const estadoOt = (e: string) => ESTADOS_OT[e] ?? { etiqueta: e, tono: 'neutro' as Tono }

/** `OT-2026-0042`: año de apertura y consecutivo. */
export const folioOt = (id: number, abierta: string) => `OT-${abierta.slice(0, 4)}-${String(id).padStart(4, '0')}`

export type Vertice = [number, number]

/** Anillo exterior del borrador (MultiPolygon GeoJSON) sin el vértice de cierre. */
export function verticesDe(borrador: unknown): Vertice[] {
  const c = (borrador as { coordinates?: number[][][][] } | null | undefined)?.coordinates?.[0]?.[0]
  return c ? (c.slice(0, -1).map(([x, y]) => [x, y]) as Vertice[]) : []
}
