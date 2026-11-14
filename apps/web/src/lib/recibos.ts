import { z } from 'zod'

/** Servicios de la vivienda en el orden de la pantalla (RF-40). */
export const Servicio = z.enum(['luz', 'agua', 'predial'])
export type Servicio = z.infer<typeof Servicio>

export const SERVICIOS: Record<Servicio, { nombre: string; cuenta: string }> = {
  luz: { nombre: 'Luz', cuenta: 'RPU' },
  agua: { nombre: 'Agua', cuenta: 'Cuenta' },
  predial: { nombre: 'Predial', cuenta: 'Clave' },
}

/** De dónde llegó cada recibo (ERS §13.3): se muestra siempre. */
export const ORIGENES: Record<string, string> = {
  convenio_archivo: 'Convenio',
  carga_ciudadano: 'Carga ciudadana',
  captura_ventanilla: 'Ventanilla',
  proveedor_simulado: 'Proveedor (simulado)',
  padron_predial: 'Padrón predial',
}

type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro'
const ESTADOS: Record<string, { etiqueta: string; tono: Tono }> = {
  pendiente: { etiqueta: 'Pendiente', tono: 'aviso' },
  pagado: { etiqueta: 'Pagado', tono: 'exito' },
  vencido: { etiqueta: 'Vencido', tono: 'error' },
  en_aclaracion: { etiqueta: 'En aclaración', tono: 'info' },
}
export const estadoRecibo = (estado: string) => ESTADOS[estado] ?? { etiqueta: estado, tono: 'neutro' as const }

const corto = new Intl.DateTimeFormat('es-MX', { day: 'numeric', month: 'short', timeZone: 'UTC' })
const mes = new Intl.DateTimeFormat('es-MX', { month: 'short', year: 'numeric', timeZone: 'UTC' })

/** "15 sep – 14 nov" (fechas sin hora del API, en UTC para no correr un día). */
export const formatoPeriodo = (inicio: string, fin: string) => `${corto.format(new Date(inicio))} – ${corto.format(new Date(fin))}`
/** Mes en que cierra el periodo: "nov 2026". */
export const formatoMes = (fin: string) => mes.format(new Date(fin))
