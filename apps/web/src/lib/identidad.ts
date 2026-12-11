type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro'

/** Estados de la validación de identidad de una cuenta (RF-MOR-01/02). */
export const ESTADOS_IDENTIDAD: Record<string, { etiqueta: string; tono: Tono }> = {
  sin_enviar: { etiqueta: 'Sin validar', tono: 'aviso' },
  por_revisar: { etiqueta: 'En revisión', tono: 'info' },
  observada: { etiqueta: 'Corrige tus documentos', tono: 'aviso' },
  validada: { etiqueta: 'Validada', tono: 'exito' },
  rechazada: { etiqueta: 'Rechazada', tono: 'error' },
}

/** #721: lo último que decidió el Gestor; si la cuenta volvió a enviar, es que antes le pidieron corrección. */
export const ultimaDecision = (estado: string) =>
  estado === 'validada' ? 'Validó' : estado === 'rechazada' ? 'Rechazó' : 'Pidió corrección'

/**
 * RF-CTA-05: lo que dijo RENAPO de la CURP declarada. `bloquea`: con eso no se puede validar
 * (la API responde 409); un nombre distinto o sin respuesta lo decide el Gestor con los documentos.
 */
export const RENAPO: Record<string, { etiqueta: string; tono: Tono; bloquea?: true }> = {
  coincide: { etiqueta: 'RENAPO confirma la CURP y el nombre', tono: 'exito' },
  nombre_distinto: { etiqueta: 'La CURP existe, pero el nombre no coincide: revísalo con la identificación', tono: 'aviso' },
  no_encontrada: { etiqueta: 'RENAPO no tiene esa CURP', tono: 'error', bloquea: true },
  dada_de_baja: { etiqueta: 'La CURP está dada de baja en RENAPO', tono: 'error', bloquea: true },
  sin_respuesta: { etiqueta: 'RENAPO no respondió; se vuelve a consultar sola', tono: 'neutro' },
}

/** Texto de RENAPO para el Gestor; `null` = aún no se consulta (la cola tarda unos segundos). */
export function renapo(resultado: string | null | undefined) {
  return RENAPO[resultado ?? ''] ?? { etiqueta: 'Aún no se consulta en RENAPO', tono: 'neutro' as Tono }
}
