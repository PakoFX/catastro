type Tono = 'exito' | 'aviso' | 'error' | 'neutro'
const ESTADOS: Record<string, { etiqueta: string; tono: Tono }> = {
  pendiente: { etiqueta: 'Pendiente', tono: 'aviso' },
  pagado: { etiqueta: 'Pagado', tono: 'exito' },
  vencido: { etiqueta: 'Vencido', tono: 'error' },
}
export const estadoRecibo = (estado: string) => ESTADOS[estado] ?? { etiqueta: estado, tono: 'neutro' as const }

const corto = new Intl.DateTimeFormat('es-MX', { day: 'numeric', month: 'short', timeZone: 'UTC' })
const mes = new Intl.DateTimeFormat('es-MX', { month: 'short', year: 'numeric', timeZone: 'UTC' })

/** "15 sep – 14 nov" (fechas sin hora del API, en UTC para no correr un día). */
export const formatoPeriodo = (inicio: string, fin: string) => `${corto.format(new Date(inicio))} – ${corto.format(new Date(fin))}`
/** Mes en que cierra el periodo: "nov 2026". */
export const formatoMes = (fin: string) => mes.format(new Date(fin))
