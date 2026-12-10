import { describe, expect, test } from 'bun:test'

import { superficies } from './superficie'

describe('EVE-14 · superficies', () => {
  test('sin plano manda la escritura', () => {
    expect(superficies('123.00')).toEqual({ principal: '123.00', difiere: false })
    expect(superficies('123.00', null)).toEqual({ principal: '123.00', difiere: false })
  })
  test('con plano manda el plano y avisa si difiere de la escritura', () => {
    expect(superficies('123.00', '91.00')).toEqual({ principal: '91.00', difiere: true, escritura: '123.00', diferencia: '−32.00' })
    expect(superficies('200.00', '215.50')).toEqual({ principal: '215.50', difiere: true, escritura: '200.00', diferencia: '+15.50' })
  })
  test('dentro de la tolerancia (1 m² o 0.5 %) no avisa', () => {
    expect(superficies('123.00', '122.00')).toEqual({ principal: '122.00', difiere: false })
    expect(superficies('1000.00', '1004.90')).toEqual({ principal: '1004.90', difiere: false })
    expect(superficies('1000.00', '1005.01').difiere).toBe(true)
  })
})
