import { describe, expect, test } from 'bun:test'

import { CADA_MS, TOPE_MS, intervaloRecibo } from './esperaRecibo'

describe('intervaloRecibo', () => {
  test('pregunta cada 3 s solo con el pago confirmado y sin recibo', () => {
    expect(intervaloRecibo(true, false, false)).toBe(CADA_MS)
    expect(CADA_MS).toBe(3_000)
  })

  test('deja de preguntar al llegar el recibo, sin pago confirmado o al pasar el tope', () => {
    expect(intervaloRecibo(true, true, false)).toBe(false)
    expect(intervaloRecibo(false, false, false)).toBe(false)
    expect(intervaloRecibo(true, false, true)).toBe(false)
  })

  test('el tope es de unos 2 minutos', () => {
    expect(TOPE_MS).toBe(120_000)
  })
})
