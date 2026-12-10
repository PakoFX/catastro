import { describe, expect, test } from 'bun:test'

import { destinoConSesion, esPersonal, inicioTramite, tieneAlgunPermiso } from './roles'

describe('esPersonal', () => {
  test('ciudadano y persona moral no son personal', () => {
    expect([esPersonal('CIU'), esPersonal('MOR'), esPersonal('GES'), esPersonal('ADM')]).toEqual([false, false, true, true])
  })
})

describe('tieneAlgunPermiso', () => {
  test('acepta si la sesión tiene al menos uno de los permisos pedidos', () => {
    expect(tieneAlgunPermiso({ permisos: ['predio:ver:todos'] }, ['predio:ver:todos'])).toBe(true)
    expect(tieneAlgunPermiso({ permisos: ['usuario:administrar:todos'] }, ['predio:ver:todos'])).toBe(false)
    expect(tieneAlgunPermiso({ permisos: ['predio:ver:instrumento'] }, ['predio:ver:propios', 'predio:ver:instrumento'])).toBe(true)
    expect(tieneAlgunPermiso({ permisos: [] }, ['predio:ver:todos'])).toBe(false)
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
    expect(destinoConSesion({ rol: 'CIU', segundo_factor: false }, '/mis-tramites')).toEqual({ tipo: 'ir', href: '/mis-tramites' })
    expect(destinoConSesion({ rol: 'CIU', segundo_factor: false })).toEqual({ tipo: 'ir', href: '/mis-predios' })
    expect(destinoConSesion({ rol: 'MOR', segundo_factor: false })).toEqual({ tipo: 'ir', href: '/mis-predios' })
    expect(destinoConSesion({ rol: 'GES', segundo_factor: true })).toEqual({ tipo: 'ir', href: '/personal' })
    expect(destinoConSesion({ rol: 'DIR', segundo_factor: true })).toEqual({ tipo: 'ir', href: '/personal' })
    expect(destinoConSesion({ rol: 'ADM', segundo_factor: true })).toEqual({ tipo: 'ir', href: '/personal' })
    expect(destinoConSesion({ rol: 'DIR', segundo_factor: true }, '/personal/visor-catastral?zona=suburbana')).toEqual({
      tipo: 'ir',
      href: '/personal/visor-catastral?zona=suburbana',
    })
  })

  test('el personal sin segundo factor pasa primero por él, conservando `volver`', () => {
    expect(destinoConSesion({ rol: 'DIR', segundo_factor: false }, '/personal/conciliacion')).toEqual({
      tipo: 'segundo-factor',
      volver: '/personal/conciliacion',
    })
    expect(destinoConSesion({ rol: 'GES', segundo_factor: false })).toEqual({
      tipo: 'segundo-factor',
      volver: undefined,
    })
  })
})

test('la sesión del personal descarta destinos exclusivos del portal ciudadano', () => {
  for (const volver of ['/mis-predios?tipo=cedula', '/mis-tramites/CAT-2026-1/pago', '/recibos', '/identidad']) {
    expect(destinoConSesion({ rol: 'DIR', segundo_factor: false }, volver)).toEqual({ tipo: 'segundo-factor', volver: undefined })
    expect(destinoConSesion({ rol: 'DIR', segundo_factor: true }, volver)).toEqual({ tipo: 'ir', href: '/personal' })
  }
})
