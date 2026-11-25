import { describe, expect, test } from 'bun:test'

import { seCobra } from './seCobra'

// Como responde GET /tarifas/vigentes hoy: solo cédula y no adeudo tienen tarifa.
const tarifas = [
  { tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
  { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '200.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
]

describe('seCobra', () => {
  test('cédula y constancia de no adeudo se cobran', () => {
    expect(seCobra('cedula', tarifas)).toBe(true)
    expect(seCobra('no_adeudo', tarifas)).toBe(true)
  })

  test('el alta y los trámites sin tarifa no se cobran', () => {
    for (const tipo of ['alta', 'cambio_propietario', 'fusion', 'subdivision', 'baja', 'cambio_zona']) {
      expect(seCobra(tipo, tarifas)).toBe(false)
    }
  })

  test('sale de la API, no de una lista fija: una tarifa nueva hace cobrable su trámite', () => {
    expect(seCobra('alta', [...tarifas, { tipo_tramite: 'alta' }])).toBe(true)
    expect(seCobra('cedula', [])).toBe(false)
  })
})
