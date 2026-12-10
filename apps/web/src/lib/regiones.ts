import type { RegionManzanaOutput } from '@/lib/api/modelos'
import type { Vertice } from '@/lib/ordenes'

const normalizar = (texto: string) => texto.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim()
const metros = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 0 })

/** #490: la región con su distancia al lote, para la lista de la propuesta de manzana. */
export const etiquetaRegion = (r: RegionManzanaOutput) =>
  `${r.nombre} · ${r.distancia_m === 0 ? 'aquí está el lote' : `a ${metros.format(r.distancia_m)} m`}`

/**
 * #490: regiones que coinciden con la búsqueda (sin acentos ni mayúsculas), en el orden en que llegan (de la más cercana
 * a la más lejana). La elegida se queda aunque no coincida, para que la lista siempre la muestre.
 */
export function filtrarRegiones(regiones: readonly RegionManzanaOutput[], busqueda: string, elegida?: string): RegionManzanaOutput[] {
  const termino = normalizar(busqueda)
  if (!termino) return [...regiones]
  return regiones.filter((r) => String(r.id) === elegida || normalizar(r.nombre).includes(termino))
}

/** Centro (promedio de los vértices) del lote: de ahí se miden las regiones. */
export function centroDe(lote: readonly Vertice[]): { lon: number; lat: number } | undefined {
  if (lote.length === 0) return undefined
  const [x, y] = lote.reduce(([a, b], [lon, lat]) => [a + lon, b + lat], [0, 0])
  return { lon: x / lote.length, lat: y / lote.length }
}

/** Número de manzana a tres dígitos, como en la clave catastral. */
export const numeroManzana = (n: number) => String(n).padStart(3, '0')
