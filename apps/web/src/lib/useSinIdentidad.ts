import { useQuery } from '@tanstack/react-query'

import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { faltaEntregarIdentidad } from '@/lib/identidad-abierta'
import { consultaSesion, esPersonal } from '@/lib/sesion'

/** #958, #973: la cuenta ciudadana o moral que aún no entrega su identidad solo ve «Mi identidad» y su cuenta. */
export function useSinIdentidad() {
  const sesion = useQuery(consultaSesion()).data?.data
  const aplica = !!sesion && !esPersonal(sesion.rol)
  const identidad = useQuery(getMiIdentidadQueryOptions({ query: { enabled: aplica, retry: false } }))
  return faltaEntregarIdentidad(sesion, identidad.data?.data)
}
