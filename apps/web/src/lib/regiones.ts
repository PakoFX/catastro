import type { RegionManzanaOutput } from '@/lib/api/modelos'
import type { Vertice } from '@/lib/ordenes'

const metros = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 0 })

/** #490: qué tan lejos queda la región del lote. */
export const distanciaRegion = (r: RegionManzanaOutput, ubicacion = 'aquí está el lote') => (r.distancia_m === 0 ? ubicacion : `a ${metros.format(r.distancia_m)} m`)

/** #490: la región con su distancia al lote, para la lista de la propuesta de manzana. */
export const etiquetaRegion = (r: RegionManzanaOutput, ubicacion?: string) => `${r.nombre} · ${distanciaRegion(r, ubicacion)}`

/** #490: números de manzana del 1 al 999 que la región todavía no usa (ni en manzanas ni en propuestas pendientes). */
export function numerosLibres(ocupados: readonly number[]): number[] {
  const usados = new Set(ocupados)
  return Array.from({ length: 999 }, (_, i) => i + 1).filter((n) => !usados.has(n))
}

/** Centro (promedio de los vértices) del lote: de ahí se miden las regiones. */
export function centroDe(lote: readonly Vertice[]): { lon: number; lat: number } | undefined {
  if (lote.length === 0) return undefined
  const [x, y] = lote.reduce(([a, b], [lon, lat]) => [a + lon, b + lat], [0, 0])
  return { lon: x / lote.length, lat: y / lote.length }
}

/** Número de manzana a tres dígitos, como en la clave catastral. */
export const numeroManzana = (n: number) => String(n).padStart(3, '0')
