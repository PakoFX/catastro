import { describe, expect, test } from 'bun:test'

import { ErrorApi } from '@/lib/api/cliente'

import { chipRecibo, errorBusqueda } from './estadoRecibo'

describe('chipRecibo', () => {
  test('vigente, cancelado y sin recibo', () => {
    expect(chipRecibo('vigente')).toEqual({ tono: 'exito', texto: 'Vigente' })
    expect(chipRecibo('cancelado')).toEqual({ tono: 'error', texto: 'Cancelado' })
    expect(chipRecibo()).toEqual({ tono: 'neutro', texto: '—' })
  })
})

describe('errorBusqueda', () => {
  test('folio inexistente y rol sin permiso dicen qué pasó', () => {
    expect(errorBusqueda(new ErrorApi(404, { title: 'No encontramos lo que buscas' }))).toBe('No existe un recibo con ese folio')
    expect(errorBusqueda(new ErrorApi(403))).toBe('Tu rol no puede cancelar recibos')
  })

  test('lo demás usa el título del problema', () => {
    expect(errorBusqueda(new ErrorApi(0, { title: 'No hay conexión con el servidor, revisa tu internet' }))).toBe(
      'No hay conexión con el servidor, revisa tu internet',
    )
  })
})
