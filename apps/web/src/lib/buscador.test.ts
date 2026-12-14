import { expect, test } from 'vitest'

import { buscar, normalizar } from './buscador'

const elementos = [
  { id: 'cedula', texto: 'Cédula catastral. Datos de tu predio.' },
  { id: 'no_adeudo', texto: 'Constancia de no adeudo. Tu predio al corriente en el impuesto predial.' },
  { id: 'pago', texto: 'Pagar el impuesto predial. Paga en línea.' },
  { id: 'compra', texto: 'Cambio de propietario. Si vendiste o compraste un predio.' },
  { id: 'qr', texto: 'Verificar un documento con su código QR.' },
]
const ids = (q: string) => buscar(elementos, q).map((e) => e.id)

test('#960 · sin acentos, mayúsculas ni signos', () => {
  expect(normalizar('¿Vendí mi CÉDULA?')).toBe('vendi mi cedula')
  expect(ids('CEDULA')).toEqual(['cedula'])
})

test('#960 · «predial» encuentra el pago y la constancia de no adeudo', () => {
  expect(ids('predial')).toEqual(expect.arrayContaining(['pago', 'no_adeudo']))
})

test('#960 · con sinónimos sencillos: «vendí mi casa» lleva al cambio de propietario y «QR» al verificador', () => {
  expect(ids('vendí mi casa')[0]).toBe('compra')
  expect(ids('qr')).toEqual(['qr'])
  expect(ids('debo')).toEqual(['no_adeudo'])
})

test('#960 · sin palabras útiles o sin coincidencias no devuelve nada', () => {
  expect(ids('')).toEqual([])
  expect(ids('de la')).toEqual([])
  expect(ids('xilofono')).toEqual([])
})
