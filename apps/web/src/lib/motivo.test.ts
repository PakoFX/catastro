import { describe, expect, test } from 'bun:test'

import { contarPalabras, motivoCaso } from './motivo'

describe('MIG-8 · motivo de un caso', () => {
  test('cuenta solo palabras con letras', () => {
    expect(contarPalabras('  Se va  de vacaciones ')).toBe(4)
    expect(contarPalabras('12345 678')).toBe(0)
  })
  test('acepta un motivo con sentido', () => {
    expect(motivoCaso.safeParse('Se va de vacaciones').success).toBe(true)
    expect(motivoCaso.safeParse('No procede').success).toBe(true)
  })
  test('rechaza texto sin sentido, una sola palabra o muy corto', () => {
    for (const m of ['', 'aafwqf', 'aafwqfaafwqfaafwqf', 'No sé', '12345 67890 12']) expect(motivoCaso.safeParse(m).success).toBe(false)
  })
})
