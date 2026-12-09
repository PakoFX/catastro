import { describe, expect, it } from 'bun:test'

import { ErrorApi } from '@/lib/api/cliente'
import { pideSegundoFactorReciente } from '@/lib/segundo-factor'

describe('pideSegundoFactorReciente', () => {
  it('reconoce el 403 de segundo factor vencido', () => {
    expect(pideSegundoFactorReciente({ status: 403, info: { type: 'segundo-factor-reciente', title: 'Confirma tu identidad para continuar', status: 403 } })).toBe(true)
  })

  it('no confunde un 403 de permisos ni otros errores', () => {
    expect(pideSegundoFactorReciente({ status: 403, info: { type: 'prohibido', title: 'No tienes permiso para esta operación', status: 403 } })).toBe(false)
    expect(pideSegundoFactorReciente(new ErrorApi(401, { type: 'no-autenticado' }))).toBe(false)
    expect(pideSegundoFactorReciente(new Error('red'))).toBe(false)
  })
})
