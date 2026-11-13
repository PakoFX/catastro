// ponytail: bun test nativo (sin vitest); fuera de tsconfig.app porque usa bun:test.
import { expect, test } from 'bun:test'
import { z } from 'zod'
import { ErrorApi, interpretarError } from './cliente'

test('problem+json con campos', () => {
  const e = interpretarError({
    status: 422,
    info: { type: 'validacion', title: 'Revisa los datos', status: 422, campos: { curp: 'CURP inválida' } },
  })
  expect(e).toBeInstanceOf(ErrorApi)
  expect([e.status, e.tipo, e.campos.curp]).toEqual([422, 'validacion', 'CURP inválida'])
})

test('cuerpo que no es problem+json conserva el status', () => {
  const e = interpretarError({ status: 502, info: '<html>' })
  expect([e.status, e.tipo]).toEqual([502, 'desconocido'])
})

test('contrato roto y sin conexión', () => {
  expect(interpretarError(new z.ZodError([])).status).toBe(-1)
  expect(interpretarError(new TypeError('Failed to fetch')).status).toBe(0)
})
