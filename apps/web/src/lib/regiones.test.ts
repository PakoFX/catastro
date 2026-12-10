import { expect, test } from 'bun:test'

import { centroDe, etiquetaRegion, numeroManzana, numerosLibres } from './regiones'

const regiones = [
  { id: 133, nombre: 'Región 02-28 · AGEB 182-2', distancia_m: 0, siguiente_numero: 19, ocupados: [1, 2, 18] },
  { id: 108, nombre: 'Región 02-58 · AGEB 023-7', distancia_m: 1250, siguiente_numero: 7, ocupados: [] },
  { id: 5, nombre: 'Región 01-05 · AGEB 005-9', distancia_m: 4800, siguiente_numero: null, ocupados: [] },
]

test('#490 · la región dice si ahí está el lote o a cuántos metros queda', () => {
  expect(etiquetaRegion(regiones[0]!)).toBe('Región 02-28 · AGEB 182-2 · aquí está el lote')
  expect(etiquetaRegion(regiones[1]!)).toBe('Región 02-58 · AGEB 023-7 · a 1,250 m')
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

test('#490 · los números libres saltan los ocupados de la región', () => {
  const libres = numerosLibres([1, 2, 18])
  expect(libres.slice(0, 3)).toEqual([3, 4, 5])
  expect(libres).not.toContain(18)
  expect(libres).toHaveLength(996)
})
