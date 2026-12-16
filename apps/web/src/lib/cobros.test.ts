import { describe, expect, test } from 'bun:test'

import { errorCantidad, leerImporte } from './cobros'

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

describe('leerImporte (#1119)', () => {
  test('vacío o 0 no es error: ese concepto no se cobra', () => {
    for (const t of ['', '  ', '0', '0.00', '$0']) expect(leerImporte(t)).toEqual({})
  })
  test('pesos con o sin centavos, signo y comas, como los pide la API', () => {
    expect(leerImporte('500')).toEqual({ importe: '500.00' })
    expect(leerImporte('$1,250.5')).toEqual({ importe: '1250.50' })
    expect(leerImporte('.75')).toEqual({ importe: '0.75' })
    expect(leerImporte('007')).toEqual({ importe: '7.00' })
    expect(leerImporte('999999.99')).toEqual({ importe: '999999.99' })
  })
  test('lo que no es un importe válido dice por qué', () => {
    for (const t of ['abc', '10.555', '-5', '1.2.3']) expect(leerImporte(t).error).toBe('Escribe el importe en pesos, con hasta dos decimales.')
    expect(leerImporte('1000000').error).toBe('El importe máximo de un concepto es $999,999.99.')
  })
})
