import { expect, test } from 'bun:test'

import { ValidacionTrazo } from './api/modelos/validacionTrazo.zod'
import { faltaManzanaParaProponer } from './ordenes'

const lote = { valida: true, area_m2: '64.00', dentro_municipio: true }
const sinManzana = ValidacionTrazo.parse({
  valida: false,
  area_m2: '64.00',
  referencia_m2: '64.00',
  dentro_municipio: true,
  lotes: [lote],
  problema: 'El trazo no cae dentro de una manzana',
})

test('PAK-19 · un lote válido dentro del municipio puede proponer su manzana', () => {
  expect(faltaManzanaParaProponer(sinManzana)).toBe(true)
})

test.each([
  { manzana: '087' },
  { sector_rural: '900' },
  { traslape: 'Predio existente' },
  { dentro_municipio: false },
  { lotes: [{ ...lote, valida: false }] },
])('PAK-19 · deshabilita la propuesta si el servidor devuelve %j', (cambio) => {
  expect(faltaManzanaParaProponer({ ...sinManzana, ...cambio })).toBe(false)
})
