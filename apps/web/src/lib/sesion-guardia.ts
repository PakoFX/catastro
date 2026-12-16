import type { QueryClient } from '@tanstack/react-query'
import { redirect } from '@tanstack/react-router'

import { interpretarError } from '@/lib/api/cliente'
import { consultaSesion, esPersonal } from '@/lib/sesion'
import { destinoConSesion, tieneAlgunPermiso } from '@/lib/roles'

/** `beforeLoad` de pantallas hijas bajo `/personal`: sin ninguno de los permisos → 403. */
export function exigirPermiso(sesion: { permisos: readonly string[] }, permisos: readonly string[]) {
  if (!tieneAlgunPermiso(sesion, permisos)) throw redirect({ to: '/error/$codigo', params: { codigo: '403' } })
}

/** `beforeLoad` de pantallas con sesión: sin sesión → ingreso; sin ninguno de los permisos → 403. */
export async function exigirSesion(queryClient: QueryClient, volver: string, permisos: string[]) {
  const { sesion } = await obtenerSesion(queryClient, volver)
  exigirPermiso(sesion, permisos)
  return { sesion }
}

/** Los datos propios están disponibles para todos los roles una vez completado el ingreso. */
export async function exigirCuenta(queryClient: QueryClient, volver: string) {
  const { sesion } = await obtenerSesion(queryClient, volver)
  if (esPersonal(sesion.rol) && !sesion.segundo_factor) throw redirect({ to: '/segundo-factor', search: { volver } })
  return { sesion }
}

async function obtenerSesion(queryClient: QueryClient, volver: string) {
  let sesion
  try {
    sesion = (await queryClient.ensureQueryData(consultaSesion())).data
  } catch (e) {
    if (interpretarError(e).status === 401) throw redirect({ to: '/ingreso', search: { volver } })
    throw e
  }
  return { sesion }
}

/** Guardia del backoffice: sin sesión → ingreso; ciudadano → 403; personal sin TOTP → segundo factor. */
export async function exigirPersonal(queryClient: QueryClient, volver: string) {
  const { sesion } = await exigirCuenta(queryClient, volver)
  if (!esPersonal(sesion.rol)) throw redirect({ to: '/error/$codigo', params: { codigo: '403' } })
  return { sesion }
}

/**
 * `beforeLoad` de ingreso y registro: con sesión abierta no se muestra el formulario, se va a `volver` o al
 * inicio del rol (sin esto, «Iniciar trámite» → ingreso → portada se repetía). Pregunta al servidor, no a la
 * caché: una sesión vencida no debe saltarse el formulario.
 */
export async function saltarSiHaySesion(queryClient: QueryClient, volver?: string) {
  let sesion
  try {
    sesion = (await queryClient.fetchQuery({ ...consultaSesion(), staleTime: 0 })).data
  } catch {
    return // sin sesión (o sin API): se muestra el formulario
  }
  const destino = destinoConSesion(sesion, volver)
  if (destino.tipo === 'segundo-factor') throw redirect({ to: '/segundo-factor', search: { volver: destino.volver } })
  throw redirect({ href: destino.href })
}
