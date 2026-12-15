import { expect, test } from 'vitest'

import { pasosCiudadano } from './Historial'

const ev = (de: string | null, a: string, extra: { quien?: string; motivo?: string } = {}) =>
  ({ de, a, creado_en: '2026-12-10T10:00:00Z', quien: extra.quien ?? 'Gestor de casos', motivo: extra.motivo ?? null })

test('#994 · el ciudadano no ve la devolución interna del Director ni el mismo estado dos veces seguidas', () => {
  const pasos = pasosCiudadano([
    ev(null, 'recibido', { quien: 'Solicitante' }),
    ev('recibido', 'en_revision', { quien: 'Solicitante' }),
    ev('en_revision', 'por_autorizar', { motivo: 'Listo para firma' }),
    ev('por_autorizar', 'en_revision', { quien: 'Director', motivo: 'Falta revisar la colindancia' }),
    ev('en_revision', 'por_autorizar'),
    ev('por_autorizar', 'emitido', { quien: 'Director' }),
  ])
  expect(pasos.map((p) => p.titulo)).toEqual(['Recibido', 'En revisión', 'Por autorizar', 'Emitido'])
  // «por ti» en vez de «por Solicitante», y sin las notas internas del personal.
  expect(pasos[0]?.quien).toBe('ti')
  // Pasa solo a revisión al enviar los documentos: no dice «En revisión por ti», como si el ciudadano revisara.
  expect(pasos[1]?.quien).toBeNull()
  expect(pasos.map((p) => p.motivo)).toEqual([null, null, null, null])
})

test('#994 · el motivo sí se ve cuando el ciudadano tiene que corregir o el trámite se rechazó', () => {
  const pasos = pasosCiudadano([
    ev('en_revision', 'observaciones', { motivo: 'La escritura está ilegible' }),
    ev('observaciones', 'rechazado', { motivo: 'No acreditó la propiedad' }),
  ])
  expect(pasos.map((p) => p.motivo)).toEqual(['La escritura está ilegible', 'No acreditó la propiedad'])
})
