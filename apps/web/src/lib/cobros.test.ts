import { describe, expect, test } from 'bun:test'

import { errorCantidad } from './cobros'

describe('errorCantidad (#1042)', () => {
  test('vacía o 0 no es error: ese concepto no se cobra', () => {
    expect(errorCantidad(undefined, 1000)).toBeUndefined()
    expect(errorCantidad(0, 1000)).toBeUndefined()
  })
  test('un entero dentro del rango es válido', () => {
    expect(errorCantidad(1, 1000)).toBeUndefined()
    expect(errorCantidad(1000, 1000)).toBeUndefined()
  })
  test('decimal, negativo o mayor al máximo explican por qué', () => {
    expect(errorCantidad(1.5, 1000)).toBe('Escribe un número entero, sin decimales.')
    expect(errorCantidad(-2, 1000)).toBe('La cantidad no puede ser negativa.')
    expect(errorCantidad(1001, 1000)).toBe('La cantidad máxima es 1,000.')
  })
})
