import { describe, expect, test } from 'bun:test'

import { correo, identificador } from './comunes'

describe('correo e identificador', () => {
  test('quitan los espacios de los lados antes de validar', () => {
    expect(correo.parse(' ana@correo.mx ')).toBe('ana@correo.mx')
    expect(identificador.parse(' ana@correo.mx')).toBe('ana@correo.mx')
    expect(identificador.parse(' pega900101mvzrrn09 ')).toBe('PEGA900101MVZRRN09')
  })

  test('siguen rechazando lo que no es correo, CURP ni RFC', () => {
    expect(correo.safeParse('ana@').success).toBe(false)
    expect(identificador.safeParse('no soy nada').success).toBe(false)
  })
})
