import { expect, test } from 'vitest'

import { MAX_INTENTOS, conFallo, cuentaRegresiva, estadoIntentos, huella, sinFallos, type Registro } from './intentos-ingreso'

const T0 = Date.UTC(2026, 11, 11, 16, 0)
const minutos = (n: number) => T0 + n * 60_000

test('cada fallo baja los intentos que quedan', () => {
  let r: Registro = {}
  expect(estadoIntentos(r, 'ana@correo.mx', T0)).toEqual({ restantes: 5, bloqueadaHasta: null })
  r = conFallo(r, 'ana@correo.mx', T0)
  expect(estadoIntentos(r, 'ana@correo.mx', T0).restantes).toBe(4)
  r = conFallo(r, 'ana@correo.mx', T0)
  expect(estadoIntentos(r, 'ana@correo.mx', T0).restantes).toBe(3)
})

test('al quinto fallo se bloquea 15 minutos y después vuelve a contar desde cero', () => {
  let r: Registro = {}
  for (let i = 0; i < MAX_INTENTOS; i++) r = conFallo(r, 'ana@correo.mx', T0)
  expect(estadoIntentos(r, 'ana@correo.mx', minutos(14))).toEqual({ restantes: 0, bloqueadaHasta: minutos(15) })
  // Mientras está bloqueada, otro intento no cambia nada.
  expect(conFallo(r, 'ana@correo.mx', minutos(5))).toEqual(r)
  expect(estadoIntentos(r, 'ana@correo.mx', minutos(15))).toEqual({ restantes: 5, bloqueadaHasta: null })
  expect(estadoIntentos(conFallo(r, 'ana@correo.mx', minutos(16)), 'ana@correo.mx', minutos(16)).restantes).toBe(4)
})

test('cada cuenta lleva su propia cuenta, sin importar mayúsculas ni espacios', () => {
  let r = conFallo({}, 'Ana@Correo.mx ', T0)
  expect(estadoIntentos(r, 'ana@correo.mx', T0).restantes).toBe(4)
  expect(estadoIntentos(r, 'beto@correo.mx', T0).restantes).toBe(5)
  r = sinFallos(r, 'ana@correo.mx')
  expect(estadoIntentos(r, 'ana@correo.mx', T0).restantes).toBe(5)
})

test('no guarda el correo en claro', () => {
  const r = conFallo({}, 'ana@correo.mx', T0)
  expect(JSON.stringify(r)).not.toContain('ana')
  expect(Object.keys(r)).toEqual([huella('ana@correo.mx')])
})

test('la cuenta regresiva va en minutos y segundos', () => {
  expect(cuentaRegresiva(15 * 60_000)).toBe('15:00')
  expect(cuentaRegresiva(14 * 60_000 + 1_500)).toBe('14:02')
  expect(cuentaRegresiva(-5)).toBe('0:00')
})
