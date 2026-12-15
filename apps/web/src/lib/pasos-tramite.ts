/**
 * Los pasos de cada tipo de trámite, sacados de su flujo real (ERS §14.3, BPMN y `Tramites.cs`). Los usan la barra
 * del solicitante (página de pago) y el avance del caso del personal. No se copian entre tipos: cada uno tiene los suyos.
 */
type Paso = { nombre: string; estados: readonly string[] }

const EXPEDIENTE: Paso = { nombre: 'Expediente', estados: ['recibido'] }
const REVISION: Paso = { nombre: 'Revisión', estados: ['en_revision', 'observaciones'] }
// Alta, fusión y subdivisión: el Gestor propone los cobros y Dirección los autoriza antes de pagar (RF-COB-01).
const REVISION_Y_COBROS: Paso = { nombre: 'Revisión y cobros', estados: ['en_revision', 'observaciones'] }
const PAGO: Paso = { nombre: 'Pago', estados: ['por_pagar'] }

// G7: pagada, se queda con el Gestor para la captura y él la envía a firma.
const CEDULA: readonly Paso[] = [EXPEDIENTE, REVISION, PAGO, { nombre: 'Captura', estados: ['pagado'] }, { nombre: 'Firma', estados: ['por_autorizar'] }]

export const PASOS_TRAMITE: Record<string, readonly Paso[]> = {
  cedula: CEDULA,
  // RF-TRA-12: se acepta con el código del correo antes de revisión; al pagarse pasa sola a la firma del Director.
  no_adeudo: [{ nombre: 'Solicitud y aceptación', estados: ['recibido'] }, REVISION, PAGO, { nombre: 'Firma', estados: ['pagado', 'por_autorizar'] }],
  // Sin expediente: se paga y el recibo sale al confirmarse el pago.
  predial: [{ nombre: 'Orden de pago', estados: ['recibido'] }, PAGO, { nombre: 'Recibo', estados: ['pagado'] }],
  // RF-MOV-08: la visita es obligatoria solo en el alta.
  alta: [EXPEDIENTE, REVISION_Y_COBROS, PAGO, { nombre: 'Visita y trazo', estados: ['pagado'] }, { nombre: 'Autorización del plano', estados: ['por_autorizar'] }],
  fusion: [EXPEDIENTE, REVISION_Y_COBROS, PAGO, { nombre: 'Trazo', estados: ['pagado'] }, { nombre: 'Autorización', estados: ['por_autorizar'] }],
  subdivision: [EXPEDIENTE, REVISION_Y_COBROS, PAGO, { nombre: 'Trazo de lotes', estados: ['pagado'] }, { nombre: 'Autorización', estados: ['por_autorizar'] }],
  // RF-MOV-05: gratis; al aprobar el expediente va directo a Dirección.
  baja: [EXPEDIENTE, REVISION, { nombre: 'Autorización', estados: ['por_autorizar'] }],
  // RF-MOV-02: al pagarse corre la oposición vecinal de 15 días hábiles; Dirección autoriza cuando vence.
  cambio_propietario: [EXPEDIENTE, REVISION, PAGO, { nombre: 'Oposición y autorización', estados: ['pagado', 'por_autorizar'] }],
}

export type EstadoPaso = 'hecho' | 'actual' | 'pendiente'
const CERRADOS = ['rechazado', 'vencido', 'cancelado']

/**
 * Nombres de los pasos y en cuál va el trámite. `pagado` = ya pasó por el pago (con «por autorizar» antes de pagar,
 * como el cobro que espera a Dirección, sigue en revisión). Emitido: todos completados; cerrado sin emitir: ninguno actual.
 */
export function pasosDelTramite(tipo: string, estado: string, pagado = true) {
  const pasos = PASOS_TRAMITE[tipo] ?? CEDULA
  const conPago = pasos.indexOf(PAGO)
  const i = estado === 'emitido'
    ? pasos.length
    : estado === 'por_autorizar' && !pagado && conPago > 0
      ? conPago - 1
      : pasos.findIndex((p) => p.estados.includes(estado))
  const cerrado = CERRADOS.includes(estado)
  return {
    nombres: pasos.map((p) => p.nombre),
    deEste: (n: number): EstadoPaso => (i < 0 || cerrado ? 'pendiente' : n < i ? 'hecho' : n === i ? 'actual' : 'pendiente'),
  }
}
