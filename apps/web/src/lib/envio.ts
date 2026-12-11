import { useCallback, useRef } from 'react'

/**
 * #650: `disabled={mutacion.isPending}` no basta contra un doble clic. TanStack Query avisa el cambio a `isPending`
 * después del evento, así que el segundo clic llega con el botón todavía activo y pide lo mismo otra vez (dos trámites).
 * Este candado se cierra en el mismo clic: mientras un envío está en curso, los demás se ignoran.
 */
export function useEnvioUnico() {
  const enCurso = useRef(false)
  return useCallback(async <T>(envio: () => Promise<T>): Promise<T | undefined> => {
    if (enCurso.current) return undefined
    enCurso.current = true
    try {
      return await envio()
    } finally {
      enCurso.current = false
    }
  }, [])
}
