/** #1047: el nombre claro de cada trabajo de la cola (`auditoria.cola_trabajo.tipo`); la API sigue mandando el código. */
const NOMBRES_TRABAJO: Record<string, string> = {
  avisar_caso: 'Avisar al Gestor de un caso',
  avisar_devolucion: 'Avisar de una devolución',
  avisar_recibo_cancelado: 'Avisar de un recibo cancelado',
  avisar_tramite: 'Avisar al ciudadano de su trámite',
  conciliar: 'Conciliar pagos',
  consultar_cargo: 'Consultar cargo en Openpay',
  consultar_curp: 'Consultar CURP',
  devolver_cargo: 'Devolver un cargo',
  emitir_acuse: 'Emitir acuse de recibo',
  emitir_documento: 'Emitir documento',
  emitir_recibo: 'Emitir recibo oficial',
  enviar_correo: 'Enviar correo',
  limpiar_archivo: 'Borrar archivo sin usar',
  refrescar_adeudos: 'Actualizar adeudos del predial',
  refrescar_servicios: 'Actualizar servicios por calle',
  repartir_casos: 'Repartir casos',
  validar_documento: 'Validar documento',
  vencer_cedulas: 'Vencer cédulas',
  vencer_diferencia: 'Vencer cobro de diferencia',
  vencer_documento: 'Vencer documentos',
  vencer_observaciones: 'Vencer observaciones',
}

/** El nombre claro del trabajo; si llega uno nuevo, su código legible («nuevo_tipo» → «Nuevo tipo»). */
export function nombreTrabajo(tipo: string) {
  const conocido = NOMBRES_TRABAJO[tipo]
  if (conocido) return conocido
  const texto = tipo.replaceAll('_', ' ')
  return texto.charAt(0).toUpperCase() + texto.slice(1)
}
