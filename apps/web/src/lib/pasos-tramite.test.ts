import { describe, expect, test } from 'vitest'

import { pasosDelTramite } from './pasos-tramite'

const actual = (tipo: string, estado: string, pagado = true) => {
  const { nombres, deEste } = pasosDelTramite(tipo, estado, pagado)
  return nombres.find((_, n) => deEste(n) === 'actual') ?? null
}

describe('pasosDelTramite: cada tipo con sus propios pasos', () => {
  test('cada trámite tiene los suyos', () => {
    expect(pasosDelTramite('cedula', 'recibido').nombres).toEqual(['Expediente', 'Revisión', 'Pago', 'Captura', 'Firma'])
    expect(pasosDelTramite('no_adeudo', 'recibido').nombres).toEqual(['Solicitud y aceptación', 'Revisión', 'Pago', 'Emisión'])
    expect(pasosDelTramite('predial', 'por_pagar').nombres).toEqual(['Bimestres', 'Pago', 'Recibo'])
    expect(pasosDelTramite('baja', 'recibido').nombres).toEqual(['Expediente', 'Revisión', 'Autorización'])
    expect(pasosDelTramite('cambio_propietario', 'recibido').nombres).toEqual(['Expediente', 'Revisión', 'Pago', 'Oposición y autorización'])
  })
  test('el paso actual sale del estado', () => {
    expect(actual('cedula', 'pagado')).toBe('Captura')
    expect(actual('no_adeudo', 'por_autorizar')).toBe('Emisión')
    expect(actual('cambio_propietario', 'en_controversia')).toBe('Oposición y autorización')
    expect(actual('predial', 'por_pagar')).toBe('Pago')
    expect(actual('baja', 'por_autorizar')).toBe('Autorización')
    expect(actual('fusion', 'observaciones')).toBe('Revisión y cobros')
    expect(actual('alta', 'pagado')).toBe('Visita y trazo')
  })
  test('por autorizar antes de pagar es la autorización de los cobros, no la del plano', () => {
    expect(actual('alta', 'por_autorizar', false)).toBe('Revisión y cobros')
    expect(actual('alta', 'por_autorizar', true)).toBe('Autorización del plano')
  })
  test('emitido completa todos; cerrado sin emitir no deja ninguno actual', () => {
    const pagado = pasosDelTramite('predial', 'pagado')
    expect(pagado.nombres.every((_, n) => pagado.deEste(n) === 'hecho')).toBe(true)
    const emitido = pasosDelTramite('predial', 'emitido')
    expect(emitido.nombres.every((_, n) => emitido.deEste(n) === 'hecho')).toBe(true)
    expect(actual('cedula', 'rechazado')).toBeNull()
  })
})
