/** Nombres de los tipos de trámite (catalogo.tipo_tramite). */
export const TIPOS_TRAMITE: Record<string, string> = {
  cedula: 'Cédula catastral',
  no_adeudo: 'Constancia de no adeudo',
  alta: 'Alta de predio',
  cambio_propietario: 'Cambio de propietario',
  fusion: 'Fusión',
  subdivision: 'Subdivisión',
  baja: 'Baja',
  cambio_zona: 'Cambio de zona',
  predial: 'Pago de predial',
}

type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro'

/** Estados de la máquina del trámite (ERS §8.1), en el orden del camino feliz. */
export const ESTADOS_TRAMITE: Record<string, { etiqueta: string; tono: Tono; ayuda: string }> = {
  recibido: { etiqueta: 'Recibido', tono: 'info', ayuda: 'Sube los documentos que se piden abajo.' },
  en_revision: { etiqueta: 'En revisión', tono: 'info', ayuda: 'El Gestor revisa tu expediente y, si aplica, propone los cobros.' },
  observaciones: { etiqueta: 'Con observaciones', tono: 'aviso', ayuda: 'Corrige lo que se indica y vuelve a enviar.' },
  por_pagar: { etiqueta: 'Por pagar', tono: 'aviso', ayuda: 'Falta el pago; nadie trabaja el trámite hasta que se confirme.' },
  pagado: { etiqueta: 'Pagado', tono: 'exito', ayuda: 'Pago confirmado; sigue la revisión final y la firma.' },
  por_autorizar: { etiqueta: 'Por autorizar', tono: 'info', ayuda: 'Dirección revisa y firma el documento.' },
  emitido: { etiqueta: 'Emitido', tono: 'exito', ayuda: 'Tu documento está listo para descargar.' },
  rechazado: { etiqueta: 'Rechazado', tono: 'error', ayuda: 'El trámite no procede; revisa el motivo.' },
  vencido: { etiqueta: 'Vencido', tono: 'neutro', ayuda: 'Se agotó el plazo.' },
  cancelado: { etiqueta: 'Cancelado', tono: 'neutro', ayuda: 'Lo cancelaste.' },
}

export const estadoTramite = (e: string) => ESTADOS_TRAMITE[e] ?? { etiqueta: e, tono: 'neutro' as const, ayuda: '' }

/** DIO-11: lo obligatorio está entregado y nada rechazado ni vencido; es la misma regla con la que la API deja enviar a revisión. */
export const expedienteCompleto = (requisitos: { obligatorio: boolean; documento?: { estado: string } | null }[]) =>
  requisitos.every((r) => (r.documento ? r.documento.estado !== 'rechazado' && !(r.obligatorio && r.documento.estado === 'vencido') : !r.obligatorio))

/** Estados del documento (RF-DOC-02), como los ve quien consulta el expediente. */
export const ESTADOS_DOCUMENTO: Record<string, { etiqueta: string; tono: Tono }> = {
  // #635: subido, pero el expediente todavía no se envía a revisión.
  pendiente: { etiqueta: 'Sin enviar', tono: 'neutro' },
  validando: { etiqueta: 'Validando', tono: 'info' },
  en_revision_manual: { etiqueta: 'En revisión', tono: 'info' },
  aprobado_automatico: { etiqueta: 'Aprobado', tono: 'exito' },
  aprobado_manual: { etiqueta: 'Aprobado', tono: 'exito' },
  rechazado: { etiqueta: 'Rechazado', tono: 'error' },
  vencido: { etiqueta: 'Vencido', tono: 'error' },
}
