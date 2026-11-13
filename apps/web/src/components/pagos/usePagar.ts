import { useMutation } from '@tanstack/react-query'
import { useRef } from 'react'

import { interpretarError } from '@/lib/api/cliente'
import { pagarTramite } from '@/lib/api/endpoints/pagos/pagos'
import type { SolicitudPago } from '@/lib/api/modelos'

/**
 * Cobro con `Idempotency-Key` (ERS §11.2). La clave se guarda por cuerpo: si se cae la
 * red y la persona vuelve a pulsar, viaja la misma clave y la API regresa el mismo cargo
 * en vez de cobrar otro. Con respuesta del servidor (éxito o error) se descarta.
 */
export function usePagar(folio: string) {
  const claves = useRef(new Map<string, string>())
  return useMutation({
    mutationFn: async (data: SolicitudPago) => {
      const cuerpo = JSON.stringify(data)
      const clave = claves.current.get(cuerpo) ?? crypto.randomUUID()
      claves.current.set(cuerpo, clave)
      try {
        const r = await pagarTramite(folio, data, { headers: { 'Idempotency-Key': clave } })
        claves.current.delete(cuerpo)
        return r
      } catch (e) {
        if (interpretarError(e).status !== 0) claves.current.delete(cuerpo)
        throw e
      }
    },
  })
}
