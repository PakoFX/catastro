import { describe, expect, it } from 'vitest'

import { aNumero, errorNumero, sePuedeEscribir } from './numeros-captura'

describe('números de la captura de la cédula', () => {
  it('solo deja escribir dígitos y, en el área, hasta 2 decimales', () => {
    for (const texto of ['', '120', '120.', '120,5', '120.55']) expect(sePuedeEscribir('area_m2', texto)).toBe(true)
    for (const texto of ['e', '-5', '1e5', '120.555', '1,200', '12 m']) expect(sePuedeEscribir('area_m2', texto)).toBe(false)
    for (const texto of ['19.5', '-1', '20260', 'dos']) expect(sePuedeEscribir('anio', texto)).toBe(false)
    for (const texto of ['1.5', '-2', '1e2', '1000']) expect(sePuedeEscribir('niveles', texto)).toBe(false)
  })

  it('vacío no es cero y la coma vale como punto', () => {
    expect(aNumero('')).toBeNaN()
    expect(aNumero('.')).toBeNaN()
    expect(aNumero('120,5')).toBe(120.5)
  })

  it('acepta lo mismo que la API', () => {
    for (const anio of [1800, 2026]) expect(errorNumero('anio', anio, 2026)).toBeUndefined()
    for (const anio of [NaN, 1799, 2027]) expect(errorNumero('anio', anio, 2026)).toBe('Escribe un año de 1800 a 2026')
    for (const area of [0.01, 1_000_000]) expect(errorNumero('area_m2', area)).toBeUndefined()
    for (const area of [NaN, 0, 1_000_000.01]) expect(errorNumero('area_m2', area)).toBeDefined()
    for (const niveles of [1, 100]) expect(errorNumero('niveles', niveles)).toBeUndefined()
    for (const niveles of [NaN, 0, 101]) expect(errorNumero('niveles', niveles)).toBeDefined()
  })
})
