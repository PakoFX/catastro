import { expect, test } from 'bun:test'

import { cn } from './utils'

test('cn conserva el tamaño del tema junto a un color (formularios sin brincos)', () => {
  expect(cn('text-sd text-destructive')).toBe('text-sd text-destructive')
  expect(cn('text-b1', 'text-sd')).toBe('text-sd')
})
