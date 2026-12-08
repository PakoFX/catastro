import { describe, expect, test } from 'bun:test'

import { firmaEcdsaADer, firmarRetoEfirma } from './efirma'

function crudo(mitad: number, relleno: number, ultimoR: number, ultimoS: number): Uint8Array {
  const out = new Uint8Array(mitad * 2).fill(relleno)
  out[mitad - 1] = ultimoR
  out[mitad * 2 - 1] = ultimoS
  return out
}

describe('firmaEcdsaADer', () => {
  test('P-256 con r=1 y s=1', () => {
    expect(Array.from(firmaEcdsaADer(crudo(32, 0, 1, 1)))).toEqual([
      0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01,
    ])
  })

  test('P-256 agrega el cero cuando el entero tiene el bit alto', () => {
    expect(Array.from(firmaEcdsaADer(crudo(32, 0, 0x80, 1)))).toEqual([
      0x30, 0x07, 0x02, 0x02, 0x00, 0x80, 0x02, 0x01, 0x01,
    ])
  })

  test('P-384 recorta ceros y usa longitud corta', () => {
    const firma = new Uint8Array(96)
    firma[0] = 0x80
    firma[95] = 1
    const der = firmaEcdsaADer(firma)
    expect(der[0]).toBe(0x30)
    expect(der[1]).toBe(0x36)
    expect(Array.from(der.subarray(2, 5))).toEqual([0x02, 0x31, 0x00])
    expect(Array.from(der.subarray(-3))).toEqual([0x02, 0x01, 0x01])
  })

  test('P-521 usa longitud larga', () => {
    const der = firmaEcdsaADer(crudo(66, 1, 1, 1))
    expect(Array.from(der.subarray(0, 3))).toEqual([0x30, 0x81, 0x88])
    expect(der).toHaveLength(139)
    expect(Array.from(der.subarray(3, 5))).toEqual([0x02, 0x42])
  })

  test('rechaza una firma de longitud impar', () => {
    expect(() => firmaEcdsaADer(new Uint8Array(63))).toThrow('formato esperado')
  })
})

describe('firmarRetoEfirma', () => {
  test('rechaza una llave privada elegida como .cer', async () => {
    const pem = '-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----'
    const cer = new File([pem], 'llave.cer')
    const key = new File([new Uint8Array([1])], 'llave.key')
    await expect(firmarRetoEfirma({ cer, key }, 'cmV0bw==')).rejects.toThrow('llave privada')
  })

  test('rechaza un PKCS8 DER elegido como .cer', async () => {
    const par = (await crypto.subtle.generateKey(
      { name: 'ECDSA', namedCurve: 'P-256' },
      true,
      ['sign', 'verify'],
    )) as CryptoKeyPair
    const pkcs8 = await crypto.subtle.exportKey('pkcs8', par.privateKey)
    const cer = new File([pkcs8], 'llave.cer')
    const key = new File([new Uint8Array([1])], 'llave.key')
    await expect(firmarRetoEfirma({ cer, key }, 'cmV0bw==')).rejects.toThrow('llave privada')
  })

  test('firma un reto con ECDSA y entrega la firma en DER', async () => {
    const par = (await crypto.subtle.generateKey(
      { name: 'ECDSA', namedCurve: 'P-256' },
      true,
      ['sign', 'verify'],
    )) as CryptoKeyPair
    const pkcs8 = await crypto.subtle.exportKey('pkcs8', par.privateKey)
    const cer = new File([new Uint8Array([0x30, 0x00])], 'certificado.cer')
    const key = new File([pkcs8], 'llave.key')

    const firmado = await firmarRetoEfirma({ cer, key }, btoa('reto'))
    const firma = Uint8Array.from(atob(firmado.firma), (c) => c.charCodeAt(0))

    expect(Array.from(Uint8Array.from(atob(firmado.certificado_der), (c) => c.charCodeAt(0)))).toEqual([0x30, 0x00])
    expect(firma[0]).toBe(0x30)
  })
})
