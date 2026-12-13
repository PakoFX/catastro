import type { QueryClient } from '@tanstack/react-query'
import { redirect } from '@tanstack/react-router'

import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { faltaEntregarIdentidad, rutaAbiertaSinIdentidad } from '@/lib/identidad-abierta'
import { esPersonal } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

/**
 * `beforeLoad` de las pantallas del portal (#958): sin entregar la INE, cualquier otra página regresa a «Mi identidad».
 * Sin sesión, con el personal o si la consulta falla, no estorba: el servidor ya niega lo que necesita la identidad.
 */
export async function exigirIdentidadEntregada(queryClient: QueryClient, pathname: string) {
  if (rutaAbiertaSinIdentidad(pathname)) return
  // Una visita sin sesión ya tiene la consulta en error: no se vuelve a preguntar en cada página.
  if (queryClient.getQueryState(consultaSesion().queryKey)?.status === 'error') return
  let sesion
  let identidad
  try {
    sesion = (await queryClient.ensureQueryData(consultaSesion())).data
    if (esPersonal(sesion.rol)) return
    // Sin reintentos: si la API no responde, la página no espera (el servidor ya niega lo que pide la identidad).
    identidad = (await queryClient.ensureQueryData(getMiIdentidadQueryOptions({ query: { retry: false } }))).data
  } catch {
    return
  }
  if (faltaEntregarIdentidad(sesion, identidad)) throw redirect({ to: '/identidad' })
}
