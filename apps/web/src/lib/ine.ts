import { z } from 'zod'

import { curp } from './esquemas/comunes'

const nueveDigitos = z.string().trim().regex(/^\d{9}$/, 'Son 9 dígitos, sin espacios')

/** Las mismas reglas que `NumerosIne` en `Catastro.Core`. */
export const esquemaNumerosIne = z.object({ cic: nueveDigitos, identificador_ciudadano: nueveDigitos })
export type NumerosIne = z.infer<typeof esquemaNumerosIne>

/** Lo que se toma de la credencial: los números del reverso, y la CURP y el nombre del frente. */
export const esquemaConsultaIne = esquemaNumerosIne.extend({
  curp,
  nombre: z.string().trim().min(3, 'Escribe el nombre como aparece en la credencial').max(200, 'Máximo 200 caracteres'),
})
export type DatosConsultaIne = z.infer<typeof esquemaConsultaIne>

/**
 * Números del QR pequeño del reverso (RF-DOC-03): `http://qr.ine.mx/<OCR 13><emisión 2><CIC 9>/…`, y el identificador
 * del ciudadano son los últimos 9 del OCR. Los otros dos QR van cifrados para la app del INE. `null` = no es ese QR.
 */
export function numerosDelQr(texto: string): NumerosIne | null {
  const n = /^https?:\/\/qr\.ine\.mx\/\d{4}(\d{9})\d{2}(\d{9})(?:\/|$)/i.exec(texto.trim())
  return n?.[1] && n[2] ? { cic: n[2], identificador_ciudadano: n[1] } : null
}

/** Si la credencial es de quien tiene la cuenta, en una frase. */
export function textoCotejo(c: { coincide_curp: boolean; coincide_nombre: boolean }): string {
  if (c.coincide_curp && c.coincide_nombre) return 'La CURP y el nombre coinciden con la cuenta.'
  if (c.coincide_curp) return 'El nombre no coincide con la cuenta.'
  if (c.coincide_nombre) return 'La CURP no coincide con la cuenta.'
  return 'Ni la CURP ni el nombre coinciden con la cuenta.'
}

export const RESULTADOS_INE: Record<string, { etiqueta: string; tono: 'exito' | 'aviso' | 'error' }> = {
  vigente: { etiqueta: 'Vigente', tono: 'exito' },
  no_vigente: { etiqueta: 'No vigente', tono: 'error' },
  no_encontrada: { etiqueta: 'No encontrada', tono: 'aviso' },
}
