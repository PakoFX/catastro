import { expect, test } from 'vitest'

import { ordenarPasos, pasosCiudadano } from './Historial'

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

const paso = (clave: string, fecha: string) => ({ clave, titulo: clave, fecha, quien: null })

test('#1070 · a la misma hora, el documento aprobado va antes de «Por pagar» y el reparto después del estado', () => {
  const mismo = '2026-12-15T06:46:12.345Z'
  const pasos = ordenarPasos([
    [paso('Escritura: aprobado', mismo)],
    [paso('Recibido', '2026-12-15T06:40:00Z'), paso('En revisión', '2026-12-15T06:41:00Z'), paso('Por pagar', mismo)],
    [paso('Reparto', '2026-12-15T06:41:00Z'), paso('Tomó el caso', '2026-12-15T06:45:00Z')],
  ])
  expect(pasos.map((p) => p.clave)).toEqual(['Recibido', 'En revisión', 'Reparto', 'Tomó el caso', 'Escritura: aprobado', 'Por pagar'])
})

test('#1070 · dentro de una lista se respeta el orden en que llegaron aunque compartan la hora', () => {
  const mismo = '2026-12-15T06:46:00Z'
  expect(ordenarPasos([[paso('a', mismo), paso('b', mismo), paso('c', mismo)]]).map((p) => p.clave)).toEqual(['a', 'b', 'c'])
})
