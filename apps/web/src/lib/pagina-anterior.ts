import { useSyncExternalStore } from 'react'
import { useRouterState } from '@tanstack/react-router'
import type { AnyRouter, ParsedLocation } from '@tanstack/react-router'

/** Por cada entrada del historial (su llave), la ruta de la página desde la que se llegó a ella. */
const anteriores = new Map<string, string>()
// #1128: se anota al resolverse la navegación, a veces después de pintar la página: quien lee se vuelve a pintar.
const oyentes = new Set<() => void>()
let version = 0
function anotar(llave: string, ruta: string) {
  anteriores.set(llave, ruta)
  version++
  oyentes.forEach((o) => o())
}

/**
 * Anota de qué página se llegó a cada entrada del historial, para que «Volver» diga a dónde regresa.
 * Solo cuenta lo que avanza (un enlace) o reemplaza la entrada; ir atrás o adelante no cambia nada.
 */
export function anotarDesdeDondeLlego(desde: ParsedLocation | undefined, hacia: ParsedLocation) {
  const llave = hacia.state.__TSR_key
  if (!desde || !llave || anteriores.has(llave)) return
  const previa = desde.state.__TSR_key ? anteriores.get(desde.state.__TSR_key) : undefined
  if (desde.pathname === hacia.pathname || hacia.state.__TSR_index === desde.state.__TSR_index) {
    // Misma página con otro filtro, o una entrada reemplazada: conserva de dónde se llegó a ella.
    if (previa) anotar(llave, previa)
  } else if (hacia.state.__TSR_index === desde.state.__TSR_index + 1) {
    anotar(llave, desde.pathname)
  }
}

export function recordarPaginaAnterior(router: AnyRouter) {
  return router.subscribe('onResolved', ({ fromLocation, toLocation }) => anotarDesdeDondeLlego(fromLocation, toLocation))
}

/** La ruta de la página desde la que se llegó a esa entrada del historial, si se sabe. */
export const paginaAnteriorDe = (llave: string | undefined) => (llave ? anteriores.get(llave) : undefined)

/** La ruta de la página desde la que se llegó a la actual, si se sabe. */
export function usePaginaAnterior(): string | undefined {
  useSyncExternalStore((o) => { oyentes.add(o); return () => oyentes.delete(o) }, () => version)
  return paginaAnteriorDe(useRouterState({ select: (s) => s.location.state.__TSR_key }))
}

const PAGINAS: [RegExp, string][] = [
  [/^\/$/, 'Volver al inicio'],
  [/^\/mis-predios\/?$/, 'Volver a Mis predios'],
  [/^\/mis-predios\/tramites\/?$/, 'Volver a Trámites del predio'],
  [/^\/mis-tramites\/?$/, 'Volver a Mis trámites'],
  // #1132: el catálogo «Trámites en línea».
  [/^\/tramites\/?$/, 'Volver a los trámites'],
  [/^\/mis-tramites\/[^/]+/, 'Volver al trámite'],
  [/^\/mis-consultas/, 'Volver a Mis consultas'],
  [/^\/servicios\//, 'Volver a la información del trámite'],
  [/^\/recibos\/?$/, 'Volver a Recibos del predial'],
  [/^\/ayuda\/?$/, 'Volver a Preguntas frecuentes'],
]

/** «Volver a …» según la página, o nada si no es una que se sepa nombrar. */
export function textoVolver(ruta: string | undefined): string | undefined {
  return ruta === undefined ? undefined : PAGINAS.find(([patron]) => patron.test(ruta))?.[1]
}
