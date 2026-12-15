import { describe, expect, test } from 'bun:test'

import { textoAviso } from './avisos-texto'

const base = { folio: 'CAT-2026-000100', tipo: 'cedula', recibido: true, creado_en: '2026-12-15T10:00:00Z' }

describe('textoAviso (#1093)', () => {
  test('los sucesos del caso dicen qué pasó, con el motivo cuando lo hay', () => {
    expect(textoAviso({ ...base, evento: 'pagado' }).titulo).toBe('Pago confirmado')
    expect(textoAviso({ ...base, evento: 'devuelto', por: 'Dora Directora', motivo: 'Falta el plano' }).detalle)
      .toBe('Cédula catastral · Dora Directora lo regresó para corregirlo. Motivo: Falta el plano')
    expect(textoAviso({ ...base, evento: 'cobros_devueltos', motivo: 'Son dos planos' }).detalle).toContain('Motivo: Son dos planos')
    expect(textoAviso({ ...base, evento: 'oposicion' }).titulo).toBe('Oposición presentada')
    expect(textoAviso({ ...base, evento: 'emitido' }).titulo).toBe('Trámite emitido')
  })
  test('sin evento sigue como antes: correcciones, nuevo y asignación', () => {
    expect(textoAviso({ ...base, documentos_corregidos: true }).titulo).toBe('Correcciones enviadas')
    expect(textoAviso({ ...base, nuevo: true, recibido: false }).detalle).toBe('Cédula catastral · está libre en la bandeja.')
    expect(textoAviso({ ...base, motivo: 'Se va de vacaciones' })).toEqual({ titulo: 'Caso asignado', detalle: 'Se va de vacaciones' })
  })
})
