import { useQuery } from '@tanstack/react-query'

import { getListarRolesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { NOMBRE_ROL } from '@/lib/sesion'

export const ESTADOS_USUARIO = {
  activo: { etiqueta: 'Activo', tono: 'exito' },
  bloqueado: { etiqueta: 'Bloqueado', tono: 'error' },
  sin_verificar: { etiqueta: 'Sin verificar', tono: 'aviso' },
  baja: { etiqueta: 'Baja', tono: 'neutro' },
} as const

export const OPCIONES_ROL = Object.entries(NOMBRE_ROL).map(([valor, etiqueta]) => ({ valor, etiqueta, base: valor }))
export const OPCIONES_ESTADO = Object.entries(ESTADOS_USUARIO).map(([valor, e]) => ({ valor, etiqueta: e.etiqueta }))

/** Ciudadanos y personas morales se registran solos; no se dan de alta como personal. */
export const esDelPersonal = (o: { base: string }) => o.base !== 'CIU' && o.base !== 'MOR'

/** Roles para elegir: los 7 de sistema y los creados (del API). Mientras carga, los de sistema. */
export function useOpcionesRol() {
  const { data } = useQuery(getListarRolesQueryOptions())
  return data?.data.elementos.map((r) => ({ valor: r.clave, etiqueta: r.nombre, base: r.base })) ?? OPCIONES_ROL
}

export const estadoUsuario = (estado: string) =>
  ESTADOS_USUARIO[estado as keyof typeof ESTADOS_USUARIO] ?? { etiqueta: estado, tono: 'neutro' as const }
