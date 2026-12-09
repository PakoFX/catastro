import { interpretarError } from '@/lib/api/cliente'

/** Tipo del problema con el que la API pide confirmar otra vez el segundo factor (RF-CTA-08). */
export const SEGUNDO_FACTOR_RECIENTE = 'segundo-factor-reciente'

/**
 * ¿La API rechazó una operación sensible (firmar, autorizar, cambiar roles o permisos, cancelar recibos)
 * porque el segundo factor de la sesión tiene más de 30 minutos?
 */
export function pideSegundoFactorReciente(e: unknown): boolean {
  const error = interpretarError(e)
  return error.status === 403 && error.tipo === SEGUNDO_FACTOR_RECIENTE
}
