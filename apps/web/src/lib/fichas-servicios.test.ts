import { expect, test } from 'vitest'

import { FICHAS_SERVICIOS, requisitoRepresentacionPredioAjeno } from './fichas-servicios'

test('KAT-368 · las fichas de cédula y no adeudo explican la representación de predios ajenos', () => {
  expect(FICHAS_SERVICIOS.cedula.requisitos).toContain(requisitoRepresentacionPredioAjeno)
  expect(FICHAS_SERVICIOS.no_adeudo.requisitos).toContain(requisitoRepresentacionPredioAjeno)
})
