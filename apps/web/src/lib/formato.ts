const fecha = new Intl.DateTimeFormat('es-MX', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'America/Mexico_City' })
const pesos = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' })

/** Fecha ISO del API → "13 nov 2026, 10:42" en hora de Coatzacoalcos. */
export const formatoFecha = (iso?: string | null) => (iso ? fecha.format(new Date(iso)) : '—')

/** Monto decimal en texto del API → "$969.98". Sin aritmética: solo formato. */
export const formatoPesos = (monto: `${number}`) => pesos.format(monto)
