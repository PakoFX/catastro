import { z } from 'zod'

/**
 * Intentos fallidos de inicio de sesión, contados en este navegador por cada correo, CURP o RFC.
 *
 * La API responde lo mismo a una contraseña mal escrita, a una cuenta que no existe y a una bloqueada (RF-CTA-10), así
 * que no puede decir cuántos intentos quedan sin revelar qué cuentas existen. La pantalla lleva su propia cuenta con la
 * misma regla que el servidor (5 fallos seguidos bloquean 15 minutos, `Infra/Postgres/Cuentas.cs`) y pasa igual exista
 * la cuenta o no. El bloqueo de verdad lo sigue haciendo el servidor; esto solo avisa.
 */
export const MAX_INTENTOS = 5
export const MINUTOS_BLOQUEO = 15

const CLAVE = 'catastro.intentos-ingreso'
const MAX_CUENTAS = 20

const esquemaCuenta = z.object({ fallos: z.number().int().min(0), hasta: z.number().nullable() })
const esquema = z.record(z.string(), esquemaCuenta)
type Cuenta = z.infer<typeof esquemaCuenta>
export type Registro = z.infer<typeof esquema>

/** Cómo va una cuenta: cuántos intentos le quedan o hasta cuándo está bloqueada (milisegundos). */
export type EstadoIntentos = { restantes: number; bloqueadaHasta: number | null }

/** Huella del identificador (FNV-1a): el correo, la CURP o el RFC no se guardan en claro. */
export function huella(identificador: string) {
  const texto = identificador.trim().toLowerCase()
  let h = 0x811c9dc5
  for (let i = 0; i < texto.length; i++) {
    h ^= texto.charCodeAt(i)
    h = Math.imul(h, 0x01000193)
  }
  return (h >>> 0).toString(36)
}

function cuenta(registro: Registro, id: string, ahora: number): Cuenta {
  const c = registro[huella(id)]
  // Pasado el bloqueo, el servidor ya puso el contador en cero.
  return !c || (c.hasta !== null && ahora >= c.hasta) ? { fallos: 0, hasta: null } : c
}

export function estadoIntentos(registro: Registro, id: string, ahora: number): EstadoIntentos {
  const c = cuenta(registro, id, ahora)
  return { restantes: c.hasta === null ? MAX_INTENTOS - c.fallos : 0, bloqueadaHasta: c.hasta }
}

/** Un fallo más; al quinto, el servidor bloquea 15 minutos y vuelve a contar desde cero. */
export function conFallo(registro: Registro, id: string, ahora: number): Registro {
  const actual = cuenta(registro, id, ahora)
  if (actual.hasta !== null) return registro // Bloqueada: el servidor no cuenta estos intentos.
  const fallos = actual.fallos + 1
  const nueva = fallos >= MAX_INTENTOS ? { fallos: 0, hasta: ahora + MINUTOS_BLOQUEO * 60_000 } : { fallos, hasta: null }
  // Solo las cuentas más recientes, para que el registro no crezca sin fin.
  const otras = Object.entries(registro).filter(([k]) => k !== huella(id)).slice(-(MAX_CUENTAS - 1))
  return { ...Object.fromEntries(otras), [huella(id)]: nueva }
}

/** Lo que falta del bloqueo como «14:59» (minutos y segundos, sin pasar de cero). */
export function cuentaRegresiva(ms: number) {
  const segundos = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(segundos / 60)}:${String(segundos % 60).padStart(2, '0')}`
}

/** Entró: se olvida su cuenta. */
export function sinFallos(registro: Registro, id: string): Registro {
  const { [huella(id)]: _, ...resto } = registro
  return resto
}

export function leerIntentos(): Registro {
  try {
    const r = esquema.safeParse(JSON.parse(localStorage.getItem(CLAVE) ?? '{}'))
    return r.success ? r.data : {}
  } catch {
    return {}
  }
}

export function guardarIntentos(registro: Registro) {
  try {
    localStorage.setItem(CLAVE, JSON.stringify(registro))
  } catch {
    // Sin almacenamiento: la cuenta dura lo que dure la pestaña.
  }
}
