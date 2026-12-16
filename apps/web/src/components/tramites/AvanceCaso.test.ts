import { describe, expect, test } from 'vitest'

import { queFalta } from './AvanceCaso'

const doc = (estado: string | null, obligatorio = true) => ({
  clave: 'X', nombre: 'Doc', obligatorio, condicion: null,
  documento: estado ? { id: 1, estado, mime: 'application/pdf', bytes: 1, subido_en: '2026-12-15T00:00:00Z', motivo_rechazo: null } : null,
})
const t = (estado: string, requisitos = [doc('en_revision_manual')], tipo = 'cedula') => ({ tipo, estado, requisitos }) as Parameters<typeof queFalta>[0]

describe('queFalta: lo que le dice al Gestor el avance del caso', () => {
  test('en revisión cuenta los documentos que le toca revisar', () => {
    expect(queFalta(t('en_revision', [doc('en_revision_manual'), doc('en_revision_manual'), doc('aprobado_manual')]))).toBe('Te toca: revisar 2 documentos del expediente.')
  })
  test('recibido dice cuántos obligatorios faltan', () => {
    expect(queFalta(t('recibido', [doc(null), doc(null, false)]))).toContain('le falta subir 1 documento obligatorio')
    expect(queFalta(t('recibido', [doc('pendiente')]))).toContain('falta que envíe el expediente')
  })
  test('pagado depende del tipo', () => {
    expect(queFalta(t('pagado'))).toBe('Te toca: capturar la cédula y enviarla a firma.')
    expect(queFalta(t('pagado', [], 'alta'))).toContain('programar la visita')
    expect(queFalta(t('pagado', [], 'fusion'))).toBe('Te toca: trazar el predio fusionado y enviarlo a Dirección.')
  })
  // #1174: con los cobros propuestos ya no le toca al Gestor proponerlos.
  test('en un movimiento, «Qué falta» sigue la propuesta de cobros', () => {
    const alta = t('en_revision', [doc('aprobado_manual')], 'alta')
    expect(queFalta(alta)).toBe('Te toca: proponer los cobros; Dirección los autoriza y se abre el pago.')
    expect(queFalta(alta, { propuesta: 'por_autorizar' })).toBe('Espera a Dirección: autoriza los cobros propuestos.')
    expect(queFalta(alta, { propuesta: 'por_autorizar', autoriza: true })).toBe('Te toca: autorizar, devolver o rechazar los cobros propuestos.')
    expect(queFalta(alta, { propuesta: 'cancelada' })).toContain('corregir los cobros que devolvió Dirección')
    expect(queFalta(alta, { propuesta: 'pendiente' })).toContain('falta que pague')
    expect(queFalta(t('en_revision', [doc('aprobado_manual')], 'fusion'), { propuesta: 'por_autorizar' })).toContain('Espera a Dirección')
    // Lo que falta revisar va primero.
    expect(queFalta(t('en_revision', [doc('en_revision_manual')], 'subdivision'), { propuesta: 'por_autorizar' })).toContain('revisar 1 documento')
  })
  test('la baja no se cobra y el cambio de propietario espera la oposición', () => {
    expect(queFalta(t('en_revision', [doc('aprobado_manual')], 'baja'))).toContain('sin cobro')
    expect(queFalta(t('por_autorizar', [], 'cambio_propietario'))).toContain('plazo de oposición')
  })
  test('por pagar y terminados', () => {
    expect(queFalta(t('por_pagar'))).toContain('falta que pague')
    expect(queFalta(t('rechazado'))).toBe('Terminado: rechazado.')
  })
})
