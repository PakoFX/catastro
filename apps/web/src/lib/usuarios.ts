import { NOMBRE_ROL } from '@/lib/sesion'

export const ESTADOS_USUARIO = {
  activo: { etiqueta: 'Activo', tono: 'exito' },
  bloqueado: { etiqueta: 'Bloqueado', tono: 'error' },
  sin_verificar: { etiqueta: 'Sin verificar', tono: 'aviso' },
  baja: { etiqueta: 'Baja', tono: 'neutro' },
} as const

export const OPCIONES_ROL = Object.entries(NOMBRE_ROL).map(([valor, etiqueta]) => ({ valor, etiqueta }))
export const OPCIONES_ESTADO = Object.entries(ESTADOS_USUARIO).map(([valor, e]) => ({ valor, etiqueta: e.etiqueta }))

export const estadoUsuario = (estado: string) =>
  ESTADOS_USUARIO[estado as keyof typeof ESTADOS_USUARIO] ?? { etiqueta: estado, tono: 'neutro' as const }
