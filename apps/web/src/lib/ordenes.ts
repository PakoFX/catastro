import type { ComponentProps } from 'react'

import type { Chip } from '@/components/datos/Chip'
import type { OposicionOrdenOutput, ValidacionTrazoOutput } from '@/lib/api/modelos'
import { formatoDia } from '@/lib/formato'

type Tono = ComponentProps<typeof Chip>['tono']

export const ESTADOS_OT: Record<string, { etiqueta: string; tono: Tono }> = {
  abierta: { etiqueta: 'Abierta', tono: 'info' },
  en_trazo: { etiqueta: 'Borrador', tono: 'aviso' },
  por_autorizar: { etiqueta: 'Por autorizar', tono: 'info' },
  devuelta: { etiqueta: 'Devuelta al Gestor', tono: 'aviso' },
  cerrada: { etiqueta: 'Autorizada', tono: 'exito' },
  cancelada: { etiqueta: 'Cancelada', tono: 'neutro' },
}

export const estadoOt = (e: string) => ESTADOS_OT[e] ?? { etiqueta: e, tono: 'neutro' as Tono }

/** `OT-2026-0042`: año de apertura y consecutivo. */
export const folioOt = (id: number, abierta: string) => `OT-${abierta.slice(0, 4)}-${String(id).padStart(4, '0')}`

/** Motivo del cambio de propietario (RF-MOV-11). */
export const MOTIVOS_CAMBIO: Record<string, string> = { compra: 'Compra o donación', herencia: 'Herencia', sentencia: 'Sentencia' }

/** «Quedan 12 días hábiles»: cuánto falta del plazo de oposición, contado por la API con el calendario. */
export const cuentaRegresiva = (dias: number) =>
  dias === 0 ? 'Hoy es el último día del plazo' : dias === 1 ? 'Queda 1 día hábil' : `Quedan ${dias} días hábiles`

/** #1065: por qué el Director todavía no puede autorizar el cambio de propietario; `null` si ya puede. La API exige lo mismo. */
export function esperaParaAutorizar(o?: OposicionOrdenOutput | null) {
  if (!o) return null
  if (o.oposiciones.some((x) => !x.a_favor)) return 'Podrás autorizar cuando resuelvas las oposiciones y termine el plazo.'
  if (o.plazo_vencido) return null
  const desde = new Date(o.plazo)
  desde.setUTCDate(desde.getUTCDate() + 1)
  return `Podrás autorizar a partir del ${formatoDia(desde.toISOString())}. ${cuentaRegresiva(o.dias_habiles_restantes)}.`
}

export type Vertice = [number, number]

/**
 * TerraDraw rechaza en silencio los polígonos con más de 9 decimales, y Google Earth exporta KML con ~15:
 * el trazo importado no se pintaba. 8 decimales son ~1 mm en Coatzacoalcos.
 */
export const DECIMALES_DIBUJO = 8
export const redondearVertice = ([lng, lat]: Vertice): Vertice => [Number(lng.toFixed(DECIMALES_DIBUJO)), Number(lat.toFixed(DECIMALES_DIBUJO))]

export function faltaManzanaParaProponer(v?: ValidacionTrazoOutput | null) {
  return v?.lotes.length === 1 && v.lotes[0]?.valida === true && v.dentro_municipio &&
    !v.manzana && !v.sector_rural && !v.traslape
}

/** Con qué se compara el área trazada, según el movimiento. */
export const ROTULO_REFERENCIA: Record<string, string> = {
  alta: 'Área en escritura',
  fusion: 'Suma de los predios',
  subdivision: 'Predio madre',
}

export const ZONAS = [
  { valor: 'urbana', etiqueta: 'Urbana' },
  { valor: 'suburbana', etiqueta: 'Suburbana' },
  { valor: 'rural', etiqueta: 'Rural' },
]
export const zona = (v?: string | null) => ZONAS.find((z) => z.valor === v)?.etiqueta ?? 'Sin zona'
