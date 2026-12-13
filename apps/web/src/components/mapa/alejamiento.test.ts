import { expect, test } from 'bun:test'

import { URBANO, zoomMinimo } from './alejamiento'

// Ancho de la caja en grados de longitud que se ve con un zoom dado en un contenedor de `ancho` px.
const grados = (ancho: number, zoom: number) => (ancho * 360) / (512 * 2 ** zoom)

test('RF-MAP-01 · #912 al máximo alejamiento la ciudad cubre el mapa en escritorio y en el teléfono', () => {
  const urbano = URBANO[1][0] - URBANO[0][0]
  for (const [ancho, alto] of [[1280, 598], [360, 492], [640, 212]]) {
    const z = zoomMinimo(ancho, alto, 11, 12.5)
    // Lo que se ve de ancho nunca es más que la mancha urbana: no quedan franjas vacías a los lados.
    expect(grados(ancho, z)).toBeLessThanOrEqual(urbano + 1e-9)
  }
  expect(zoomMinimo(1280, 598, 11, 12.5)).toBeCloseTo(12.1, 1)
  expect(zoomMinimo(360, 492, 11, 12.5)).toBeCloseTo(11.8, 1)
})

test('RF-MAP-02 · #912 el zoom mínimo no pasa del nivel del municipio ni baja del piso', () => {
  expect(zoomMinimo(3840, 2160, 11, 12.5)).toBe(12.5)
  expect(zoomMinimo(120, 80, 11, 12.5)).toBe(11)
})
