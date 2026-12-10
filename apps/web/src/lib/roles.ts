// Reglas de navegación por rol. Sin dependencias del API: se prueban con `bun test` sin cargar el entorno de Vite.

/** Mismo criterio que `Rol::es_personal` en catastro-core. */
export const esPersonal = (rol: string) => rol !== 'CIU' && rol !== 'MOR'

/** Si la sesión tiene al menos uno de los permisos pedidos. */
export const tieneAlgunPermiso = (sesion: { permisos: readonly string[] }, permisos: readonly string[]) =>
  permisos.some((p) => sesion.permisos.includes(p))

/**
 * A dónde lleva «Iniciar trámite»: sin sesión, al ingreso (y de ahí a sus predios); ciudadano o persona moral, a sus
 * predios, donde se elige el predio y se inicia el trámite; el personal, a su backoffice.
 */
export const inicioTramite = (sesion?: { rol: string }): 'ingreso' | 'mis-predios' | 'personal' =>
  !sesion ? 'ingreso' : esPersonal(sesion.rol) ? 'personal' : 'mis-predios'

/** A dónde va quien ya tiene sesión: personal sin TOTP → segundo factor; si no, `volver` o el inicio de su rol. */
export function destinoConSesion(
  sesion: { rol: string; segundo_factor: boolean },
  volver?: string,
): { tipo: 'segundo-factor'; volver?: string } | { tipo: 'ir'; href: string } {
  if (esPersonal(sesion.rol) && !sesion.segundo_factor) return { tipo: 'segundo-factor', volver }
  return { tipo: 'ir', href: volver ?? (esPersonal(sesion.rol) ? '/personal' : '/mis-predios') }
}
