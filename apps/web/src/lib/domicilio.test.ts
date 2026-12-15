import { describe, expect, it } from 'vitest'

import { componerDomicilio } from '@/lib/domicilio'

describe('componerDomicilio (#984)', () => {
  it('solo calle y número cuando no hay más datos', () => {
    expect(componerDomicilio(' Hidalgo ', '12', false)).toBe('Hidalgo 12')
  })

  it('sin número se escribe S/N', () => {
    expect(componerDomicilio('Prolongación Hidalgo', '', true, { interior: 'B' })).toBe('Prolongación Hidalgo S/N int. B')
  })

  it('agrega manzana, lote, edificio y departamento en ese orden, y omite los vacíos', () => {
    expect(componerDomicilio('Hidalgo', '12', false, { manzana: '3', lote: '5', edificio: 'Torre B', interior: '302' })).toBe(
      'Hidalgo 12 Mz 3 Lt 5 edif. Torre B int. 302',
    )
    expect(componerDomicilio('Hidalgo', '12', false, { manzana: ' ', edificio: 'Torre B' })).toBe('Hidalgo 12 edif. Torre B')
  })
})
