import { describe, expect, test } from 'bun:test'

import { renapo } from './identidad'

describe('renapo', () => {
  test('solo lo que RENAPO niega impide validar', () => {
    expect(renapo('no_encontrada').bloquea).toBe(true)
    expect(renapo('dada_de_baja').bloquea).toBe(true)
    expect(renapo('nombre_distinto').bloquea).toBeUndefined()
    expect(renapo('sin_respuesta').bloquea).toBeUndefined()
    expect(renapo('coincide').tono).toBe('exito')
  })

  test('sin consulta todavía', () => {
    expect(renapo(null).etiqueta).toBe('Aún no se consulta en RENAPO')
    expect(renapo('otra_cosa').etiqueta).toBe('Aún no se consulta en RENAPO')
  })
})
