import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect } from 'react'

import {
  getAvisosCasosQueryKey, getAvisosLeidosQueryKey, getCasosPorAutorizarQueryKey, getCobrosPorAutorizarQueryKey,
  useMarcarAvisoLeido, useMarcarAvisoNoLeido, useMarcarAvisosLeidos,
} from '@/lib/api/endpoints/tramites/tramites'

/** Las campanas (personal y ciudadano) vuelven a pedir lo que cambió al marcar leído o no leído. */
function useRefrescarCampanas() {
  const queryClient = useQueryClient()
  return useCallback(() => {
    for (const queryKey of [getAvisosCasosQueryKey(), getCobrosPorAutorizarQueryKey(), getCasosPorAutorizarQueryKey(), getAvisosLeidosQueryKey()]) {
      void queryClient.invalidateQueries({ queryKey })
    }
  }, [queryClient])
}

/**
 * #1051, #1117: quien abre un trámite da por leídos sus avisos: el contador de la campana baja sin recargar. Si falla
 * no se avisa: el aviso solo sigue contando y se intenta otra vez la próxima vez que lo abra. `estado` vuelve a
 * marcarlo si el trámite cambia mientras está abierto (el aviso del ciudadano depende del estado).
 */
export function useMarcarLeido(folio: string, activo: boolean, estado?: string) {
  const refrescar = useRefrescarCampanas()
  const { mutate } = useMarcarAvisoLeido({ mutation: { onSuccess: refrescar, onError: () => {} } })
  useEffect(() => {
    if (activo) mutate({ folio })
  }, [folio, activo, estado, mutate])
}

/** #1117: marcar un aviso como leído o no leído sin abrirlo, y «Marcar todas como leídas». */
export function useMarcarAvisos() {
  const refrescar = useRefrescarCampanas()
  const mutation = { onSuccess: refrescar }
  const leida = useMarcarAvisoLeido({ mutation })
  const noLeida = useMarcarAvisoNoLeido({ mutation })
  const todas = useMarcarAvisosLeidos({ mutation })
  return {
    marcar: (folio: string, leido: boolean) => (leido ? leida : noLeida).mutate({ folio }),
    todas: (folios: string[]) => todas.mutate({ data: { folios: folios.slice(0, 100) } }),
    ocupado: leida.isPending || noLeida.isPending || todas.isPending,
    fallo: leida.isError || noLeida.isError || todas.isError,
  }
}
