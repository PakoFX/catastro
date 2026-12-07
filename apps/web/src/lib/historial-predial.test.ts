import { describe, expect, test } from 'bun:test'

import type { ReciboPredialOutput } from '@/lib/api/modelos'

import { aniosConRecibos, anioElegido, csvHistorial, ENCABEZADOS_CSV, nombreCsv, recibosDelAnio } from './historial-predial'

const recibo = (inicio: string, fin: string, estado: string, pagado_en: string | null = null): ReciboPredialOutput => ({
  clave: '0104000010100100700001',
  periodo_inicio: inicio,
  periodo_fin: fin,
  fecha_emision: inicio,
  fecha_limite: fin,
  importe: '1234.50',
  estado,
  pagado_en,
})

const recibos = [
  recibo('2026-01-01', '2026-02-28', 'pendiente'),
  recibo('2025-11-01', '2025-12-31', 'vencido'),
  recibo('2025-09-01', '2025-10-31', 'pagado', '2025-09-05'),
  recibo('2023-01-01', '2023-02-28', 'pagado', '2023-01-10'),
]

describe('RF-40 · historial del predial por año', () => {
  test('años del más reciente al más viejo, sin repetir', () => {
    expect(aniosConRecibos(recibos)).toEqual([2026, 2025, 2023])
    expect(aniosConRecibos([])).toEqual([])
  })

  test('el año pedido si tiene recibos; si no, el más reciente', () => {
    expect(anioElegido([2026, 2025], 2025)).toBe(2025)
    expect(anioElegido([2026, 2025], 2024)).toBe(2026)
    expect(anioElegido([2026, 2025])).toBe(2026)
    expect(anioElegido([], 2025)).toBeUndefined()
  })

  test('solo los bimestres del año', () => {
    expect(recibosDelAnio(recibos, 2025).map((r) => r.periodo_inicio)).toEqual(['2025-11-01', '2025-09-01'])
    expect(recibosDelAnio(recibos, 2024)).toEqual([])
  })

  test('CSV con encabezados, importe exacto y sin folio', () => {
    const csv = csvHistorial(recibosDelAnio(recibos, 2025))
    expect(csv.startsWith('﻿')).toBe(true)
    expect(csv.slice(1).split('\r\n')).toEqual([
      ENCABEZADOS_CSV.join(','),
      '2025-11-01,2025-12-31,1234.50,2025-12-31,Vencido,',
      '2025-09-01,2025-10-31,1234.50,2025-10-31,Pagado,2025-09-05',
      '',
    ])
    expect(csv).not.toMatch(/folio/i)
    expect(csv).not.toContain('0104000010100100700001') // ni la cuenta de cada recibo
  })

  test('RF-PAG-09 · lo prescrito sale como «Prescrito»', () => {
    expect(csvHistorial([recibo('2020-01-01', '2020-02-29', 'prescrito')])).toContain('2020-01-01,2020-02-29,1234.50,2020-02-29,Prescrito,')
  })

  test('escapa comas y comillas', () => {
    expect(csvHistorial([recibo('2025-01-01', '2025-02-28', 'raro, "x"')])).toContain('"raro, ""x"""')
  })

  test('nombre del archivo con la clave y el año', () => {
    expect(nombreCsv(2025, '0104000010100100700001')).toBe('predial-0104000010100100700001-2025.csv')
    expect(nombreCsv(2025, null)).toBe('predial-predio-2025.csv')
  })
})
