import { expect, test } from 'vitest'

import { nombreTrabajo } from '@/lib/trabajos'

test('#1047 · los trabajos de la cola se ven con su nombre y uno nuevo no sale como código', () => {
  expect(nombreTrabajo('repartir_casos')).toBe('Repartir casos')
  expect(nombreTrabajo('conciliar')).toBe('Conciliar pagos')
  expect(nombreTrabajo('vencer_observaciones')).toBe('Vencer observaciones')
  expect(nombreTrabajo('tipo_que_aun_no_existe')).toBe('Tipo que aun no existe')
})
