import { useSyncExternalStore } from 'react'
import { z } from 'zod'

/**
 * Campana del ciudadano: qué avisos ya abrió, en este navegador. La llave es folio + estado: si el trámite vuelve a
 * cambiar (otra vez observaciones, o ya se puede pagar), es un aviso nuevo y vuelve a contar.
 */
const CLAVE = 'catastro.avisos-leidos'
const MAXIMO = 200
const esquema = z.array(z.string().max(80)).max(MAXIMO)
const oyentes = new Set<() => void>()

export const llaveAviso = (folio: string, estado: string) => `${folio}:${estado}`

/** La visita va en lugar del estado: si la cambian de fecha, es un aviso nuevo. */
export const marcaVisita = (v: { id: number; programada?: string | null }) => `visita-${v.id}-${v.programada}`

function leer(): string[] {
  try {
    const r = esquema.safeParse(JSON.parse(localStorage.getItem(CLAVE) ?? '[]'))
    return r.success ? r.data : []
  } catch {
    return []
  }
}

let cache = leer()

export function marcarAvisoLeido(folio: string, estado: string) {
  const llave = llaveAviso(folio, estado)
  if (cache.includes(llave)) return
  cache = [...cache, llave].slice(-MAXIMO)
  try {
    localStorage.setItem(CLAVE, JSON.stringify(cache))
  } catch {
    // Sin almacenamiento: lo leído dura lo que dure la pestaña.
  }
  oyentes.forEach((o) => o())
}

function suscribir(oyente: () => void) {
  oyentes.add(oyente)
  return () => oyentes.delete(oyente)
}

/** Las llaves (`folio:estado`) de los avisos ya abiertos. */
export function useAvisosLeidos(): readonly string[] {
  return useSyncExternalStore(suscribir, () => cache, () => cache)
}
