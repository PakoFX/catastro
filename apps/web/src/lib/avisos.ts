import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'

import {
  getAvisosCasosQueryKey, getCasosPorAutorizarQueryKey, getCobrosPorAutorizarQueryKey, useMarcarAvisoLeido,
} from '@/lib/api/endpoints/tramites/tramites'

/**
 * #1051: el personal que abre un trámite da por leídos sus avisos: el contador de la campana baja sin recargar. Si
 * falla no se avisa: el aviso solo sigue contando y se intenta otra vez la próxima vez que lo abra.
 */
export function useMarcarLeido(folio: string, activo: boolean) {
  const queryClient = useQueryClient()
  const { mutate } = useMarcarAvisoLeido({
    mutation: {
      onSuccess: () => {
        void queryClient.invalidateQueries({ queryKey: getAvisosCasosQueryKey() })
        void queryClient.invalidateQueries({ queryKey: getCobrosPorAutorizarQueryKey() })
        void queryClient.invalidateQueries({ queryKey: getCasosPorAutorizarQueryKey() })
      },
      onError: () => {},
    },
  })
  useEffect(() => {
    if (activo) mutate({ folio })
  }, [folio, activo, mutate])
}
