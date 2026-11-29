import { describe, expect, test } from 'bun:test'

import { destinoConSesion, esPersonal, inicioTramite } from './roles'

describe('esPersonal', () => {
  test('ciudadano y persona moral no son personal', () => {
    expect([esPersonal('CIU'), esPersonal('MOR'), esPersonal('GES'), esPersonal('ADM')]).toEqual([false, false, true, true])
  })
})

describe('inicioTramite', () => {
  test('sin sesión va al ingreso; ciudadano y persona moral a sus predios; el personal a su backoffice', () => {
    expect(inicioTramite()).toBe('ingreso')
    expect(inicioTramite({ rol: 'CIU' })).toBe('mis-predios')
    expect(inicioTramite({ rol: 'MOR' })).toBe('mis-predios')
    expect(inicioTramite({ rol: 'GES' })).toBe('personal')
  })
})

describe('destinoConSesion', () => {
  test('con sesión regresa a `volver`, o al inicio de su rol', () => {
    expect(destinoConSesion({ rol: 'CIU', segundo_factor: false }, '/mis-predios')).toEqual({ tipo: 'ir', href: '/mis-predios' })
    expect(destinoConSesion({ rol: 'CIU', segundo_factor: false })).toEqual({ tipo: 'ir', href: '/' })
    expect(destinoConSesion({ rol: 'DIR', segundo_factor: true })).toEqual({ tipo: 'ir', href: '/personal' })
  })

  test('el personal sin segundo factor pasa primero por él, conservando `volver`', () => {
    expect(destinoConSesion({ rol: 'CAJ', segundo_factor: false }, '/personal/conciliacion')).toEqual({
      tipo: 'segundo-factor',
      volver: '/personal/conciliacion',
    })
  })
})
