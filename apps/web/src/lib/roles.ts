// Reglas de navegación por rol. Sin dependencias del API: se prueban con `bun test` sin cargar el entorno de Vite.

import type { TipoServicio } from './fichas-servicios'

/** Mismo criterio que `Rol::es_personal` en catastro-core. */
export const esPersonal = (rol: string) => rol !== 'CIU' && rol !== 'MOR'

/** Si la sesión tiene al menos uno de los permisos pedidos. */
export const tieneAlgunPermiso = (sesion: { permisos: readonly string[] }, permisos: readonly string[]) =>
  permisos.some((p) => sesion.permisos.includes(p))

export const PERMISOS_MIS_PREDIOS = ['predio:ver:propios', 'predio:ver:instrumento']
export const PERMISOS_MIS_TRAMITES = ['tramite:solicitar:propios', 'tramite:solicitar:instrumento']

export function puedeAbrirServicio(sesion: { permisos: readonly string[] }, tipo: TipoServicio) {
  if (!tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS)) return false
  if (tipo === 'recibos') return true
  if (tipo === 'cedula' || tipo === 'no_adeudo') return tieneAlgunPermiso(sesion, PERMISOS_MIS_TRAMITES)
  return sesion.permisos.includes('tramite:solicitar:propios')
}

/**
 * A dónde lleva «Iniciar trámite»: sin sesión, al ingreso (y de ahí a sus predios); ciudadano o persona moral, a sus
 * predios, donde se elige el predio y se inicia el trámite; el personal, a su backoffice.
 */
export const inicioTramite = (sesion?: { rol: string }): 'ingreso' | 'mis-predios' | 'personal' =>
  !sesion ? 'ingreso' : esPersonal(sesion.rol) ? 'personal' : 'mis-predios'

/** A dónde va quien ya tiene sesión: personal sin TOTP → segundo factor; si no, `volver` o el inicio de su rol (el
 * ciudadano, la portada; el personal, su tablero). */
export function destinoConSesion(
  sesion: { rol: string; segundo_factor: boolean },
  volver?: string,
): { tipo: 'segundo-factor'; volver?: string } | { tipo: 'ir'; href: string } {
  const personal = esPersonal(sesion.rol)
  // Los enlaces de los trámites ciudadanos pueden traer este destino incluso antes del segundo factor.
  const rutaCiudadana = /^\/(mis-predios|mis-tramites|recibos|identidad)(?=[/?#]|$)/.test(volver ?? '')
  const retorno = personal && rutaCiudadana ? undefined : volver
  if (personal && !sesion.segundo_factor) return { tipo: 'segundo-factor', volver: retorno }
  return { tipo: 'ir', href: retorno ?? (personal ? '/personal' : '/') }
}
