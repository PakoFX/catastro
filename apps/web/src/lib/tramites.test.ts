import { describe, expect, test } from 'bun:test'

import { expedienteCompleto, observacionesPorEnviar } from './tramites'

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

describe('observacionesPorEnviar (#1049)', () => {
  const req = (nombre: string, estado: string | null, obligatorio = true) => ({ nombre, obligatorio, documento: estado ? { estado } : null })

  test('mientras quede algo por revisar no se envían', () => {
    expect(observacionesPorEnviar([req('Escritura', 'rechazado'), req('Croquis', 'en_revision_manual')])).toBeNull()
  })

  test('con todo revisado manda lo rechazado y lo obligatorio que falta', () => {
    expect(observacionesPorEnviar([req('INE', 'aprobado_automatico'), req('Escritura', 'rechazado'), req('Croquis', 'aprobado_manual'), req('Plano', null)]))
      .toEqual(['Escritura', 'Plano'])
  })

  test('sin nada que corregir no hay observaciones; el opcional que falta no cuenta', () => {
    expect(observacionesPorEnviar([req('INE', 'aprobado_manual'), req('Carta poder', null, false)])).toBeNull()
  })
})
