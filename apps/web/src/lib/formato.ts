const fecha = new Intl.DateTimeFormat('es-MX', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'America/Mexico_City' })
const pesos = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' })

/** Fecha ISO del API → "13 nov 2026, 10:42" en hora de Coatzacoalcos. */
export const formatoFecha = (iso?: string | null) => (iso ? fecha.format(new Date(iso)) : '—')

/** Monto decimal en texto del API ("969.98") → "$969.98". Intl formatea el texto exacto: sin pasar por number. */
export const formatoPesos = (monto: string) => pesos.format(monto as Intl.StringNumericLiteral)

const dia = new Intl.DateTimeFormat('es-MX', { dateStyle: 'long', timeZone: 'UTC' })
/** Fecha sin hora del API ("2026-10-03") → "3 de octubre de 2026". En UTC para que no se corra un día. */
export const formatoDia = (iso?: string | null) => (iso ? dia.format(new Date(iso)) : '—')

const metros = new Intl.NumberFormat('es-MX', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
/** Superficie decimal en texto ("1250.5") → "1,250.50 m²". */
export const formatoSuperficie = (m2?: string | null) => (m2 ? `${metros.format(m2 as Intl.StringNumericLiteral)} m²` : '—')

/** Clave catastral de 22 dígitos agrupada por nivel (estado, municipio, zona, región, manzana, lote, edificio, depto., verificador). */
export const formatoClave = (clave?: string | null) =>
  clave?.replace(/^(\d{2})(\d{3})(\d{4})(\d{2})(\d{3})(\d{3})(\d{2})(\d{2})(\d)$/, '$1 $2 $3 $4 $5 $6 $7 $8 $9') ?? '—'

export type DatosDireccion = {
  calle_frente?: string | null
  numero_postal?: string | null
  colonia?: string | null
}

/** Dirección corta de un predio, con separador configurable para textos y listados. */
export const formatoDireccion = (
  predio?: DatosDireccion | null,
  opciones: { incluirColonia?: boolean; separador?: string } = {},
) => {
  if (!predio) return ''
  const calle = [predio.calle_frente?.trim(), predio.numero_postal?.trim()].filter(Boolean).join(' ')
  const partes = [calle]
  if (opciones.incluirColonia !== false && predio.colonia?.trim()) partes.push(predio.colonia.trim())
  return partes.filter(Boolean).join(opciones.separador ?? ', ') || 'Sin dirección'
}

/** Hoy en Coatzacoalcos (UTC−6 fijo), como `AAAA-MM-DD`. */
export const hoyLocal = () => new Date(Date.now() - 6 * 3_600_000).toISOString().slice(0, 10)
