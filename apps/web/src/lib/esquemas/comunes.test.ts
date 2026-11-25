import { expect, test } from 'bun:test'

import { celular, curp, folioRecibo, rfc } from './comunes'

test('CURP, RFC y celular: mismos casos que catastro-core', () => {
  expect(curp.parse(' pega900101mvzrrn09 ')).toBe('PEGA900101MVZRRN09')
  expect(curp.safeParse('PEGA900101').success).toBe(false)
  expect(rfc.safeParse('PEGA900101AB1').success).toBe(true)
  expect(rfc.safeParse('ABC900101AB1').success).toBe(true)
  expect(celular.safeParse('+52 229-123-4567').success).toBe(true)
  expect(celular.safeParse('229 123 456').success).toBe(false)
})

test('folio del recibo oficial: REC-año-7 dígitos', () => {
  expect(folioRecibo.parse(' rec-2026-0000451 ')).toBe('REC-2026-0000451')
  expect(folioRecibo.safeParse('REC-2026-451').success).toBe(false)
  expect(folioRecibo.safeParse('CED-2026-0000451').success).toBe(false)
  expect(folioRecibo.safeParse('').success).toBe(false)
})
