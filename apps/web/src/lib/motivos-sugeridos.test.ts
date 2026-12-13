import { expect, test } from 'vitest'

import { motivoCaso } from './motivo'
import * as motivos from './motivos-sugeridos'

const { conSugerencia, motivosDocumento, motivosDevolverMovimiento, MOTIVOS_IDENTIDAD } = motivos

test('cada sugerencia cumple la regla del motivo: se puede enviar sin editarla', () => {
  const todas = [
    ...['INE', 'ESCRITURA', 'PREDIAL', 'PODER', 'OTRO'].flatMap(motivosDocumento),
    ...motivos.MOTIVOS_RECHAZO_TRAMITE,
    ...motivos.MOTIVOS_DEVOLVER_CEDULA,
    ...motivos.MOTIVOS_REGRESAR_TRAZO,
    ...motivos.MOTIVOS_DEVOLVER_COBROS,
    ...['baja', 'cambio_propietario'].flatMap(motivosDevolverMovimiento),
    ...MOTIVOS_IDENTIDAD.observa,
    ...MOTIVOS_IDENTIDAD.rechaza,
  ]
  for (const m of todas) expect(motivoCaso.safeParse(m).success).toBe(true)
})

test('primero van los motivos propios del documento', () => {
  expect(motivosDocumento('INE')[0]).toContain('INE')
  expect(motivosDocumento('CROQUIS')).toEqual(motivosDocumento())
})

test('elegir una sugerencia no borra lo que la persona escribió', () => {
  const lista = ['Uno y otro.', 'Dos y otro.']
  expect(conSugerencia('', lista[0]!, lista)).toBe('Uno y otro.')
  expect(conSugerencia('Uno y otro.', lista[1]!, lista)).toBe('Dos y otro.')
  expect(conSugerencia('Falta la firma.', lista[0]!, lista)).toBe('Falta la firma. Uno y otro.')
  expect(conSugerencia('Falta la firma. Uno y otro.', lista[0]!, lista)).toBe('Falta la firma. Uno y otro.')
})
