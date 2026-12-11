import type { IntentoAcceso } from '@/lib/api/modelos'

type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro'

/** #768: cómo se muestra el resultado de un intento de inicio de sesión. */
export function resultadoAcceso(i: Pick<IntentoAcceso, 'exito' | 'motivo'>): { etiqueta: string; tono: Tono; detalle?: string } {
  if (i.exito) return { etiqueta: 'Entró', tono: 'exito' }
  switch (i.motivo) {
    case 'se_bloqueo':
      return {
        etiqueta: 'Se bloqueó la cuenta',
        tono: 'error',
        detalle: 'Con este intento (contraseña o código del segundo factor equivocado) se juntaron 5 fallos seguidos: la cuenta quedó bloqueada 15 minutos.',
      }
    case 'bloqueada':
      return { etiqueta: 'Durante el bloqueo', tono: 'error', detalle: 'La cuenta estaba bloqueada 15 minutos; la contraseña no se revisó.' }
    case 'inexistente':
      return { etiqueta: 'Sin cuenta', tono: 'aviso', detalle: 'Ese correo, CURP o RFC no tiene cuenta.' }
    case 'inactiva':
      return { etiqueta: 'Cuenta inactiva', tono: 'aviso', detalle: 'La contraseña era correcta, pero la cuenta está pendiente, bloqueada o de baja.' }
    default:
      return { etiqueta: 'Contraseña incorrecta', tono: 'error' }
  }
}
