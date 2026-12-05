import { useSyncExternalStore } from 'react'

/** `true` mientras la ventana cumple la consulta de medios (p. ej. `(min-width: 64rem)`, el `lg` de Tailwind). */
export function useConsultaMedios(consulta: string): boolean {
  return useSyncExternalStore(
    (avisar) => {
      const m = window.matchMedia(consulta)
      m.addEventListener('change', avisar)
      return () => m.removeEventListener('change', avisar)
    },
    () => window.matchMedia(consulta).matches,
    () => false,
  )
}
