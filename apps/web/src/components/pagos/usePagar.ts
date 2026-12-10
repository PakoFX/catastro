import { useMutation } from '@tanstack/react-query'
import { useRef } from 'react'

import { interpretarError } from '@/lib/api/cliente'
import { generarReferenciaPago, pagarTramite } from '@/lib/api/endpoints/pagos/pagos'

/**
 * Cobro con `Idempotency-Key` (ERS §11.2). La clave se guarda por cuerpo: si se cae la
 * red y la persona vuelve a pulsar, viaja la misma clave y la API regresa el mismo cargo
 * en vez de cobrar otro. Con respuesta del servidor (éxito o error) se descarta.
 */
export function usePagar(folio: string) {
  return useCargoIdempotente(folio, pagarTramite)
}

export function useReferenciaPago(folio: string) {
  return useCargoIdempotente(folio, generarReferenciaPago)
}

function useCargoIdempotente<T, R>(folio: string, enviar: (folio: string, data: T, options: RequestInit) => Promise<R>) {
  const claves = useRef(new Map<string, string>())
  return useMutation({
    mutationFn: async (data: T) => {
      const cuerpo = JSON.stringify(data)
      const clave = claves.current.get(cuerpo) ?? crypto.randomUUID()
      claves.current.set(cuerpo, clave)
      try {
        const r = await enviar(folio, data, { headers: { 'Idempotency-Key': clave } })
        claves.current.delete(cuerpo)
        return r
      } catch (e) {
        if (interpretarError(e).status !== 0) claves.current.delete(cuerpo)
        throw e
      }
    },
  })
}
