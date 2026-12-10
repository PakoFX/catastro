import { expect, test } from 'vitest'

import { formatoClave, formatoDia, formatoDireccion, formatoSuperficie } from './formato'

test('formatoClave agrupa los 22 dígitos por nivel', () => {
  expect(formatoClave('0104000010100100100008')).toBe('01 040 0001 01 001 001 00 00 8')
  expect(formatoClave('123')).toBe('123')
})

test('formatoDia no corre la fecha un día', () => expect(formatoDia('2026-10-03')).toBe('3 de octubre de 2026'))

test('formatoSuperficie usa dos decimales', () => expect(formatoSuperficie('1250.5')).toBe('1,250.50 m²'))

test('KAT-16 · formatoDireccion reúne calle, número y colonia', () => {
  expect(formatoDireccion({ calle_frente: 'Allende', numero_postal: '123', colonia: 'Centro' })).toBe('Allende 123, Centro')
  expect(formatoDireccion({ calle_frente: 'Allende', numero_postal: '123', colonia: 'Centro' }, { separador: ' · ' })).toBe('Allende 123 · Centro')
  expect(formatoDireccion({ calle_frente: 'Allende', numero_postal: '123', colonia: 'Centro' }, { incluirColonia: false })).toBe('Allende 123')
  expect(formatoDireccion({ colonia: 'Centro' })).toBe('Centro')
  expect(formatoDireccion()).toBe('')
})
