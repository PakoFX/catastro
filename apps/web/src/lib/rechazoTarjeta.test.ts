import { describe, expect, test } from 'bun:test'

import { mensajeRechazo, problemaNumero } from './rechazoTarjeta'

describe('mensajeRechazo (#490)', () => {
  test('dice en español qué revisar según lo que rechazó Openpay', () => {
    expect(mensajeRechazo('cvv2 length must be 3 digits')).toBe('Revisa el CVV: son los 3 dígitos al reverso de la tarjeta.')
    expect(mensajeRechazo('expiration_year expiration date has expired')).toBe('Revisa la fecha de vencimiento de la tarjeta.')
    expect(mensajeRechazo('card_number is invalid')).toBe('Revisa el número de la tarjeta.')
    expect(mensajeRechazo(undefined)).toBe('No se pudo validar la tarjeta. Revisa los datos o usa otra tarjeta.')
  })

  test('#1038 · usa códigos conocidos y nunca muestra la descripción externa', () => {
    expect(mensajeRechazo('detalle reservado', 3003, 402)).toBe('La tarjeta no tiene fondos suficientes.')
    expect(mensajeRechazo('detalle reservado', 2010, 402)).toBe('La autenticación 3D Secure no se completó.')
    expect(mensajeRechazo('fraud_rules', 3005, 402)).not.toContain('fraud_rules')
    expect(mensajeRechazo(undefined, undefined, 0)).toBe('No hay conexión con el servicio de pagos.')
    expect(mensajeRechazo(undefined, undefined, 503)).toBe('El servicio de pagos no está disponible.')
  })
})

describe('problemaNumero (#490)', () => {
  test('acepta Visa y Mastercard de 16 dígitos con dígito verificador correcto', () => {
    expect(problemaNumero('4111111111111111')).toBeNull()
    expect(problemaNumero('5555555555554444')).toBeNull()
    expect(problemaNumero('2223003122003222')).toBeNull()
  })
  test('rechaza otro largo, otra red o un dígito equivocado', () => {
    expect(problemaNumero('4111111111111111111')).toBe('Número de tarjeta incompleto: son 16 dígitos')
    expect(problemaNumero('411111111111')).toBe('Número de tarjeta incompleto: son 16 dígitos')
    expect(problemaNumero('6011111111111117')).toBe('Solo aceptamos Visa y Mastercard')
    expect(problemaNumero('4111111111111112')).toBe('Revisa el número: hay un dígito equivocado')
  })
})
