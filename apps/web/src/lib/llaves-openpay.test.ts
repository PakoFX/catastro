import { describe, expect, test } from 'bun:test'
import { llavesPublicasOpenpay } from './llaves-openpay'

const raiz = {
  OPENPAY_MERCHANT_ID: 'mprueba123',
  OPENPAY_PUBLIC_KEY: 'pk_prueba',
  OPENPAY_PRIVATE_KEY: 'sk_secreta',
  OPENPAY_BASE_URL: 'https://sandbox-api.openpay.mx',
}

describe('llavesPublicasOpenpay', () => {
  test('pasa solo las llaves públicas a VITE_*', () => {
    expect(llavesPublicasOpenpay(raiz, {})).toEqual({
      VITE_OPENPAY_MERCHANT_ID: 'mprueba123',
      VITE_OPENPAY_PUBLIC_KEY: 'pk_prueba',
    })
  })

  test('la llave privada nunca llega a la web', () => {
    const salida = llavesPublicasOpenpay(raiz, {})
    expect(Object.values(salida)).not.toContain('sk_secreta')
    expect(Object.keys(salida).some((k) => k.includes('PRIVATE'))).toBe(false)
  })

  test('lo que ya trae la web manda (.env.local o build args)', () => {
    expect(llavesPublicasOpenpay(raiz, { VITE_OPENPAY_MERCHANT_ID: 'mweb', VITE_OPENPAY_PUBLIC_KEY: 'pk_web' })).toEqual({})
    expect(llavesPublicasOpenpay(raiz, { VITE_OPENPAY_PUBLIC_KEY: 'pk_web' })).toEqual({
      VITE_OPENPAY_MERCHANT_ID: 'mprueba123',
    })
  })

  test('sin llaves en la raíz no inventa nada', () => {
    expect(llavesPublicasOpenpay({}, {})).toEqual({})
    expect(llavesPublicasOpenpay({ OPENPAY_MERCHANT_ID: '  ', OPENPAY_PUBLIC_KEY: '' }, {})).toEqual({})
  })

  test('un VITE_* vacío cuenta como faltante', () => {
    expect(llavesPublicasOpenpay(raiz, { VITE_OPENPAY_MERCHANT_ID: '', VITE_OPENPAY_PUBLIC_KEY: ' ' })).toEqual({
      VITE_OPENPAY_MERCHANT_ID: 'mprueba123',
      VITE_OPENPAY_PUBLIC_KEY: 'pk_prueba',
    })
  })
})
