import { expect, test } from 'bun:test'

import { filtrarColonias } from './colonias'

test('RF-MOV-01 · la búsqueda de colonias ignora acentos y mayúsculas', () => {
  const colonias = [{ nombre: 'María de la Piedad' }, { nombre: 'Centro' }]
  expect(filtrarColonias(colonias, '  MARIA  ')).toEqual([colonias[0]])
  expect(filtrarColonias(colonias, 'céntro')).toEqual([colonias[1]])
  expect(filtrarColonias(colonias, 'Olmeca')).toEqual([])
})

test('RF-MOV-01 · se muestran hasta ocho colonias', () => {
  const colonias = Array.from({ length: 10 }, (_, i) => ({ nombre: `Colonia ${i}` }))
  expect(filtrarColonias(colonias, '')).toEqual(colonias.slice(0, 8))
})
