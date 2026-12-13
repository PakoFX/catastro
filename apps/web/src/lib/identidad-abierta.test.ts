import { describe, expect, test } from 'bun:test'

import { faltaEntregarIdentidad, rutaAbiertaSinIdentidad } from './identidad-abierta'

describe('#958 · rutas abiertas sin entregar la INE', () => {
  test('Mi identidad, el verificador, la Ayuda, los avisos legales y el acceso quedan abiertos', () => {
    for (const ruta of ['/identidad', '/verificar', '/v/0193a1b2-0000-7000-8000-000000000000', '/ayuda', '/privacidad', '/terminos', '/accesibilidad', '/error/403', '/ingreso', '/segundo-factor']) {
      expect(rutaAbiertaSinIdentidad(ruta)).toBe(true)
    }
  })

  test('lo demás del portal se cierra, también con un nombre parecido', () => {
    for (const ruta of ['/', '/mis-predios', '/mis-tramites', '/mis-tramites/CAT-2026-000001', '/recibos', '/mis-consultas', '/servicios/cedula', '/identidades', '/verificarx']) {
      expect(rutaAbiertaSinIdentidad(ruta)).toBe(false)
    }
  })
})

describe('#958 · quién debe entregar primero su identidad', () => {
  test('solo la cuenta ciudadana o moral que aún no envía sus documentos', () => {
    expect(faltaEntregarIdentidad({ rol: 'CIU' }, { estado: 'sin_enviar' })).toBe(true)
    expect(faltaEntregarIdentidad({ rol: 'MOR' }, { estado: 'sin_enviar' })).toBe(true)
    for (const estado of ['por_revisar', 'observada', 'rechazada', 'validada']) {
      expect(faltaEntregarIdentidad({ rol: 'CIU' }, { estado })).toBe(false)
    }
    expect(faltaEntregarIdentidad({ rol: 'GES' }, { estado: 'sin_enviar' })).toBe(false)
    expect(faltaEntregarIdentidad(undefined, { estado: 'sin_enviar' })).toBe(false)
    expect(faltaEntregarIdentidad({ rol: 'CIU' }, undefined)).toBe(false)
  })
})
