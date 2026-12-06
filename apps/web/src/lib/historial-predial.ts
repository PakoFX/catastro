import type { ReciboPredialOutput } from '@/lib/api/modelos'

import { estadoRecibo } from './recibos'

/** RF-40: año del bimestre (el de su inicio). */
export const anioDe = (r: ReciboPredialOutput) => Number(r.periodo_inicio.slice(0, 4))

/** Años con recibos, del más reciente al más viejo. */
export const aniosConRecibos = (recibos: ReciboPredialOutput[]) => [...new Set(recibos.map(anioDe))].sort((a, b) => b - a)

/** El año pedido si tiene recibos; si no, el más reciente. */
export const anioElegido = (anios: number[], pedido?: number) => (pedido !== undefined && anios.includes(pedido) ? pedido : anios[0])

export const recibosDelAnio = (recibos: ReciboPredialOutput[], anio?: number) => recibos.filter((r) => anioDe(r) === anio)

export const ENCABEZADOS_CSV = ['Inicio del periodo', 'Fin del periodo', 'Importe', 'Fecha límite', 'Estado', 'Pagado el']

const celda = (v: string) => (/[",\r\n]/.test(v) ? `"${v.replaceAll('"', '""')}"` : v)

/**
 * Historial en CSV para hoja de cálculo: fechas `AAAA-MM-DD` e importe tal como lo manda el API (sin pasar por number).
 * Sin folios. Con BOM para que Excel respete los acentos.
 */
export function csvHistorial(recibos: ReciboPredialOutput[]) {
  const filas = recibos.map((r) => [r.periodo_inicio, r.periodo_fin, r.importe, r.fecha_limite, estadoRecibo(r.estado).etiqueta, r.pagado_en ?? ''])
  return `﻿${[ENCABEZADOS_CSV, ...filas].map((f) => f.map(celda).join(',')).join('\r\n')}\r\n`
}

export const nombreCsv = (anio: number, clave?: string | null) => `predial-${clave || 'predio'}-${anio}.csv`

/** Baja el texto como archivo desde el navegador. */
export function descargarTexto(texto: string, nombre: string, tipo = 'text/csv;charset=utf-8') {
  const url = URL.createObjectURL(new Blob([texto], { type: tipo }))
  const a = document.createElement('a')
  a.href = url
  a.download = nombre
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 0)
}
