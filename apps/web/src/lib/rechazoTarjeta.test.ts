import { describe, expect, test } from 'bun:test'

import { mensajeRechazo } from './rechazoTarjeta'

describe('mensajeRechazo (#490)', () => {
  test('dice en español qué revisar según lo que rechazó Openpay', () => {
    expect(mensajeRechazo('cvv2 length must be 3 digits')).toBe('Revisa el CVV: son los 3 dígitos al reverso de la tarjeta.')
    expect(mensajeRechazo('expiration_year expiration date has expired')).toBe('Revisa la fecha de vencimiento de la tarjeta.')
    expect(mensajeRechazo('card_number is invalid')).toBe('Revisa el número de la tarjeta.')
    expect(mensajeRechazo(undefined)).toBe('No se pudo validar la tarjeta. Revisa los datos o usa otra tarjeta.')
  })
})
