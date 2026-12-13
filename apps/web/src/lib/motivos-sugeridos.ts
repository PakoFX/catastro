/**
 * Motivos frecuentes para devolver, rechazar o pedir una corrección. Llenan el campo y se pueden editar; lo que se
 * guarda es siempre el texto final. Cada uno cumple la regla de `motivoCaso` (10 caracteres y dos palabras).
 */
const DE_CUALQUIER_DOCUMENTO = [
  'El archivo no se lee bien. Súbelo más claro y completo.',
  'Al documento le faltan páginas. Súbelo completo.',
  'El archivo no es el documento que se pidió.',
]

const POR_DOCUMENTO: Record<string, string[]> = {
  INE: ['La INE está vencida. Sube una vigente.', 'Falta un lado de la INE. Sube el frente y el reverso.'],
  ESCRITURA: ['El titular de la escritura no coincide con el del trámite.', 'La escritura es de otro predio.'],
  PREDIAL: ['El recibo de predial es de otro predio.', 'No es el último recibo de predial pagado.'],
  PODER: ['El poder no nombra a quien hace el trámite.'],
}

/** RF-DOC-05: por qué un documento no sirve; primero lo propio de ese documento. */
export const motivosDocumento = (clave?: string) => [...((clave && POR_DOCUMENTO[clave]) || []), ...DE_CUALQUIER_DOCUMENTO]

/** RF-CAS-04: por qué termina un trámite que ya no tiene arreglo. */
export const MOTIVOS_RECHAZO_TRAMITE = [
  'El solicitante no acreditó su derecho sobre el predio.',
  'El trámite está duplicado: ya hay otro igual para este predio.',
  'Los documentos entregados no corresponden a este predio.',
]

/** RF-TRA-11: qué corrige el Gestor en la captura de la cédula. */
export const MOTIVOS_DEVOLVER_CEDULA = [
  'El área o los niveles no coinciden con la construcción.',
  'El destino o la tipología no corresponden al predio.',
  'Falta capturar una construcción.',
  'Revisa los méritos y deméritos aplicados.',
]

/** RF-EDI-04: qué corrige el editor en el trazo. */
export const MOTIVOS_REGRESAR_TRAZO = [
  'Las medidas del trazo no coinciden con la escritura.',
  'El lote no está en la ubicación correcta.',
  'El trazo se encima con un predio vecino.',
]

/** RF-CAS-04 (#236): qué le falta a una baja o a un cambio de propietario. */
export const motivosDevolverMovimiento = (tipo: string) => [
  'Falta un documento que respalde el movimiento.',
  tipo === 'baja' ? 'No está comprobada la causa de la baja.' : 'El porcentaje o los datos del nuevo propietario no coinciden con el documento.',
]

/** RF-COB-01: qué corrige el Gestor en los cobros. */
export const MOTIVOS_DEVOLVER_COBROS = ['Falta un concepto por cobrar.', 'Sobra un concepto que no corresponde al trámite.', 'La cantidad de un concepto no es correcta.']

export const MOTIVOS_IDENTIDAD = {
  observa: ['La identificación no se lee bien. Súbela más clara.', 'La identificación está vencida. Sube una vigente.', 'El nombre no coincide con los datos de la cuenta.'],
  rechaza: ['Los documentos no son de la persona titular de la cuenta.', 'Los datos no coinciden con el padrón.'],
} as const

/** Lo que queda escrito al elegir una sugerencia: cambia una por otra, pero nunca borra lo que la persona escribió. */
export function conSugerencia(texto: string, sugerencia: string, sugerencias: readonly string[]) {
  const escrito = texto.trim()
  if (!escrito || sugerencias.includes(escrito)) return sugerencia
  return escrito.includes(sugerencia) ? texto : `${escrito} ${sugerencia}`
}
