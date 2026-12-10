import { expect, test } from 'bun:test'

import { esquemaNumerosIne, numerosDelQr, textoCotejo } from './ine'

test('DIO-8 · RF-DOC-03 · el QR pequeño de la INE trae el CIC y el identificador del ciudadano', () => {
  const numeros = { cic: '900000001', identificador_ciudadano: '000000001' }
  expect(numerosDelQr('http://qr.ine.mx/000100000000101900000001/20200101/P/000000')).toEqual(numeros)
  expect(numerosDelQr(' https://QR.ine.mx/000100000000101900000001 ')).toEqual(numeros)
})

test('DIO-8 · cualquier otro QR se ignora', () => {
  for (const t of [
    '',
    'cifrado',
    'https://pakofx.online/v/0198c9a0-0000-7000-8000-000000000000',
    'http://qr.ine.mx.otro.example/000100000000101900000001',
    'http://qr.ine.mx/00010000000010190000000',
    'http://qr.ine.mx/0001000000001019000000012',
  ]) {
    expect(numerosDelQr(t)).toBeNull()
  }
})

test('DIO-8 · los números son de 9 dígitos', () => {
  expect(esquemaNumerosIne.safeParse({ cic: ' 900000001 ', identificador_ciudadano: '000000001' }).success).toBe(true)
  expect(esquemaNumerosIne.safeParse({ cic: '90000000', identificador_ciudadano: '000000001' }).success).toBe(false)
})

test('DIO-8 · el cotejo dice qué es lo que no coincide', () => {
  expect(textoCotejo({ coincide_curp: true, coincide_nombre: true })).toBe('La CURP y el nombre coinciden con la cuenta.')
  expect(textoCotejo({ coincide_curp: false, coincide_nombre: true })).toBe('La CURP no coincide con la cuenta.')
  expect(textoCotejo({ coincide_curp: true, coincide_nombre: false })).toBe('El nombre no coincide con la cuenta.')
  expect(textoCotejo({ coincide_curp: false, coincide_nombre: false })).toBe('Ni la CURP ni el nombre coinciden con la cuenta.')
})
