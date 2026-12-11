import { useEffect, useState } from 'react'

const PREFIJO = 'catastro:espera:'

/** Instante (ms) hasta el que hay que esperar para `clave`; 0 si no hay espera guardada. */
export function leerEspera(clave: string): number {
  try {
    return Number(sessionStorage.getItem(PREFIJO + clave)) || 0
  } catch {
    return 0
  }
}

/** Guarda la espera en la pestaña: sobrevive a recargar la página (#772). */
export function guardarEspera(clave: string, hasta: number) {
  try {
    sessionStorage.setItem(PREFIJO + clave, String(hasta))
  } catch {
    // Sin almacenamiento (modo privado estricto): la espera vive solo en memoria.
  }
}

/** «mm:ss» para el contador. */
export const minutosSegundos = (s: number) => `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`

/**
 * #772: cuenta regresiva para volver a pedir algo (un código, un enlace). Se guarda por `clave` en la pestaña, así que
 * recargar no la reinicia. La API manda igual: esto solo evita clics que no van a servir y dice cuánto falta.
 */
export function useEspera(clave: string) {
  const [limites, setLimites] = useState<Record<string, number>>({})
  const limite = limites[clave] ?? leerEspera(clave)
  const [ahora, setAhora] = useState(Date.now)

  useEffect(() => {
    if (!limite) return
    let reloj: number | undefined
    const actualizar = () => {
      const instante = Date.now()
      setAhora(instante)
      const restante = limite - instante
      if (restante > 0) reloj = window.setTimeout(actualizar, restante % 1000 || 1000)
    }
    actualizar()
    return () => window.clearTimeout(reloj)
  }, [limite])

  const segundos = Math.max(0, Math.ceil((limite - ahora) / 1000))
  const esperar = (seg: number) => {
    const inicio = Date.now()
    const hasta = inicio + seg * 1000
    guardarEspera(clave, hasta)
    setAhora(inicio)
    setLimites((l) => ({ ...l, [clave]: hasta }))
  }
  return { segundos, texto: minutosSegundos(segundos), esperar }
}
