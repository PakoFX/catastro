import { expect, test } from 'bun:test'

import { centroDe, etiquetaRegion, filtrarRegiones, numeroManzana } from './regiones'

const regiones = [
  { id: 133, nombre: 'Región 02-28 · AGEB 182-2', distancia_m: 0, siguiente_numero: 19 },
  { id: 108, nombre: 'Región 02-58 · AGEB 023-7', distancia_m: 1250, siguiente_numero: 7 },
  { id: 5, nombre: 'Región 01-05 · AGEB 005-9', distancia_m: 4800, siguiente_numero: null },
]

test('#490 · la región dice si ahí está el lote o a cuántos metros queda', () => {
  expect(etiquetaRegion(regiones[0]!)).toBe('Región 02-28 · AGEB 182-2 · aquí está el lote')
  expect(etiquetaRegion(regiones[1]!)).toBe('Región 02-58 · AGEB 023-7 · a 1,250 m')
})

test('#490 · la búsqueda ignora acentos y mayúsculas, conserva el orden y deja la elegida', () => {
  expect(filtrarRegiones(regiones, '').map((r) => r.id)).toEqual([133, 108, 5])
  expect(filtrarRegiones(regiones, 'region 02').map((r) => r.id)).toEqual([133, 108])
  expect(filtrarRegiones(regiones, '005-9').map((r) => r.id)).toEqual([5])
  expect(filtrarRegiones(regiones, '005-9', '133').map((r) => r.id)).toEqual([133, 5])
})

test('#490 · el centro del lote es el promedio de sus vértices', () => {
  const c = centroDe([[-94.56, 18.15], [-94.54, 18.15], [-94.55, 18.17]])!
  expect(c.lon).toBeCloseTo(-94.55, 9)
  expect(c.lat).toBeCloseTo(18.1566667, 6)
  expect(centroDe([])).toBeUndefined()
})

test('#490 · el número de manzana va a tres dígitos', () => {
  expect(numeroManzana(7)).toBe('007')
  expect(numeroManzana(124)).toBe('124')
})
