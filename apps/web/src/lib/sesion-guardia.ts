import type { QueryClient } from '@tanstack/react-query'
import { redirect } from '@tanstack/react-router'

import { interpretarError } from '@/lib/api/cliente'
import { consultaSesion, esPersonal } from '@/lib/sesion'

/** `beforeLoad` de pantallas con sesión: sin sesión → ingreso; sin ninguno de los permisos → 403. */
export async function exigirSesion(queryClient: QueryClient, volver: string, permisos: string[]) {
  let sesion
  try {
    sesion = (await queryClient.ensureQueryData(consultaSesion())).data
  } catch (e) {
    if (interpretarError(e).status === 401) throw redirect({ to: '/ingreso', search: { volver } })
    throw e
  }
  if (!permisos.some((p) => sesion.permisos.includes(p))) throw redirect({ to: '/error/$codigo', params: { codigo: '403' } })
  return { sesion }
}

/** `beforeLoad` del backoffice: sin sesión → ingreso; ciudadano → 403; personal sin TOTP → segundo factor. */
export async function exigirPersonal(queryClient: QueryClient, volver: string) {
  let sesion
  try {
    sesion = (await queryClient.ensureQueryData(consultaSesion())).data
  } catch (e) {
    if (interpretarError(e).status === 401) throw redirect({ to: '/ingreso', search: { volver } })
    throw e
  }
  if (!esPersonal(sesion.rol)) throw redirect({ to: '/error/$codigo', params: { codigo: '403' } })
  if (!sesion.segundo_factor) throw redirect({ to: '/segundo-factor', search: { volver } })
  return { sesion }
}
