type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro'

/** Estados de la validación de identidad de una cuenta (RF-MOR-01/02). */
export const ESTADOS_IDENTIDAD: Record<string, { etiqueta: string; tono: Tono }> = {
  sin_enviar: { etiqueta: 'Sin validar', tono: 'aviso' },
  por_revisar: { etiqueta: 'En revisión', tono: 'info' },
  observada: { etiqueta: 'Corrige tus documentos', tono: 'aviso' },
  validada: { etiqueta: 'Validada', tono: 'exito' },
  rechazada: { etiqueta: 'Rechazada', tono: 'error' },
}
