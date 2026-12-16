import { useQuery } from '@tanstack/react-query'
import { useMemo } from 'react'

import { getAvisosLeidosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'

/**
 * Campana del ciudadano: qué avisos ya leyó. Se guarda en la base (#1117), así se ve igual en cualquier navegador o
 * teléfono. La llave es folio + estado: si el trámite vuelve a cambiar (otra vez observaciones, o ya se puede pagar),
 * es un aviso nuevo y vuelve a contar.
 */
export const llaveAviso = (folio: string, estado: string) => `${folio}:${estado}`

/** Las llaves (`folio:estado`) de los avisos ya leídos. Si no se pueden consultar, todo cuenta como no leído. */
export function useAvisosLeidos(activo: boolean): ReadonlySet<string> {
  const { data } = useQuery(getAvisosLeidosQueryOptions({ query: { enabled: activo, refetchOnWindowFocus: 'always' } }))
  return useMemo(() => new Set((data?.data ?? []).map((l) => llaveAviso(l.folio, l.estado))), [data])
}
