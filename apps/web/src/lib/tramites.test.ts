import { describe, expect, test } from 'bun:test'

import { expedienteCompleto } from './tramites'

const doc = (obligatorio: boolean, estado?: string) => ({ obligatorio, documento: estado ? { estado } : null })

describe('DIO-11 · expedienteCompleto', () => {
  test('falta un obligatorio: no', () => {
    expect(expedienteCompleto([doc(true, 'en_revision_manual'), doc(true)])).toBe(false)
  })
  test('obligatorios entregados, con o sin el opcional: sí', () => {
    expect(expedienteCompleto([doc(true, 'en_revision_manual'), doc(false)])).toBe(true)
    expect(expedienteCompleto([doc(true, 'en_revision_manual'), doc(false, 'en_revision_manual')])).toBe(true)
  })
  test('algo rechazado o un obligatorio vencido: no', () => {
    expect(expedienteCompleto([doc(true, 'en_revision_manual'), doc(false, 'rechazado')])).toBe(false)
    expect(expedienteCompleto([doc(true, 'vencido')])).toBe(false)
  })
})
