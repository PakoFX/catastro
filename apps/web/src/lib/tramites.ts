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

type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro' | 'exito-fuerte' | 'aviso-fuerte' | 'info-fuerte' | 'cerrado'

/**
 * Estados de la máquina del trámite (ERS §8.1), en el orden del camino feliz. #1069: cada estado con su propio color,
 * el mismo en todo el sistema; la etiqueta siempre va escrita, así que el estado no depende solo del color.
 */
export const ESTADOS_TRAMITE: Record<string, { etiqueta: string; tono: Tono; ayuda: string }> = {
  recibido: { etiqueta: 'Recibido', tono: 'neutro', ayuda: 'Sube los documentos que se piden abajo.' },
  en_revision: { etiqueta: 'En revisión', tono: 'info', ayuda: 'Un Gestor de Catastro revisa los documentos y, si el trámite se cobra, calcula cuánto se paga.' },
  observaciones: { etiqueta: 'Con observaciones', tono: 'aviso-fuerte', ayuda: 'Hay documentos por corregir: abajo dice cuál y por qué. Sube el corregido y vuelve a enviarlo.' },
  por_pagar: { etiqueta: 'Por pagar', tono: 'aviso', ayuda: 'Los documentos están aprobados y solo falta el pago. El trámite sigue en cuanto se confirme.' },
  pagado: { etiqueta: 'Pagado', tono: 'exito', ayuda: 'El pago está confirmado; Catastro termina el trámite y Dirección lo firma.' },
  por_autorizar: { etiqueta: 'Por autorizar', tono: 'info-fuerte', ayuda: 'Dirección revisa y firma el documento.' },
  emitido: { etiqueta: 'Emitido', tono: 'exito-fuerte', ayuda: 'Tu documento está listo para descargar.' },
  rechazado: { etiqueta: 'Rechazado', tono: 'error', ayuda: 'El trámite no procede por el motivo que se indica.' },
  vencido: { etiqueta: 'Vencido', tono: 'cerrado', ayuda: 'El plazo terminó sin que se completara; se puede pedir de nuevo.' },
  cancelado: { etiqueta: 'Cancelado', tono: 'cerrado', ayuda: 'Lo cancelaste.' },
}

const ESTADOS_CON_GESTOR = ['en_revision', 'observaciones', 'por_pagar', 'pagado', 'por_autorizar']

/**
 * #956, #975: «Hablar con un Gestor» solo sobre un trámite con expediente, ya enviado y en revisión o después, sin
 * terminar. El pago del predial nunca se revisa, así que no cuenta. La base exige además que haya pasado por revisión.
 */
export const puedeHablarConGestor = (t: { tipo: string; estado: string }) => t.tipo !== 'predial' && ESTADOS_CON_GESTOR.includes(t.estado)

/** RF-CAS-01: desde cuántos días hábiles restantes se avisa en rojo que el plazo de 15 vence pronto. */
export const DIAS_AVISO_PLAZO = 3

/** El plazo en palabras; `dias` = días hábiles que faltan (0 hoy, negativo si ya venció), como los manda la API. */
export function textoPlazo(dias: number) {
  if (dias < 0) return `Venció hace ${-dias} ${dias === -1 ? 'día hábil' : 'días hábiles'}`
  if (dias === 0) return 'Vence hoy'
  return dias === 1 ? 'Queda 1 día hábil' : `Quedan ${dias} días hábiles`
}

/** #927: la prioridad que calcula la API (urgente, alta o normal); la normal no lleva chip. */
export const PRIORIDADES: Record<string, { etiqueta: string; tono: 'error' | 'aviso' }> = {
  urgente: { etiqueta: 'Urgente', tono: 'error' },
  alta: { etiqueta: 'Alta', tono: 'aviso' },
}

const habiles = (n: number) => `${n} ${n === 1 ? 'día hábil' : 'días hábiles'}`

/** #927: cuánto lleva el caso desde que se solicitó, en días hábiles. */
export const textoLleva = (dias: number) => (dias <= 0 ? 'llegó hoy' : `lleva ${habiles(dias)}`)

/** #927: cuánto lleva esperando revisión el documento más viejo, en días hábiles. */
export const textoEspera = (dias: number) =>
  dias <= 0 ? 'Documento esperando revisión desde hoy' : `Documento esperando revisión desde hace ${habiles(dias)}`

export const estadoTramite = (e: string) => ESTADOS_TRAMITE[e] ?? { etiqueta: e, tono: 'neutro' as const, ayuda: '' }

const MOVIMIENTOS = ['alta', 'fusion', 'subdivision']
const TE_AVISAMOS = 'No tienes que hacer nada; te avisaremos por correo.'

/**
 * #921: qué pasa ahora y qué le toca hacer a quien pidió el trámite, en palabras sencillas y según su tipo (pensado
 * también para adultos mayores). Cada texto dice quién trabaja el trámite, si le toca hacer algo y cómo se va a enterar.
 */
export function ayudaSolicitante(tipo: string, estado: string): string {
  const movimiento = MOVIMIENTOS.includes(tipo)
  switch (estado) {
    case 'en_revision':
      return movimiento
        ? 'Un Gestor de Catastro revisa tus documentos y calcula cuánto vas a pagar. Cuando termine, te avisaremos por correo para que pagues.'
        : `Un Gestor de Catastro revisa tus documentos. ${TE_AVISAMOS} Si algo no está bien, el correo te dice qué corregir.`
    case 'por_pagar':
      return 'Tus documentos están aprobados. Solo falta pagar: abajo están el monto y las formas de pago. El trámite sigue en cuanto se confirme tu pago.'
    case 'pagado':
    case 'por_autorizar':
    case 'en_controversia':
      return queSigue(tipo, estado)
    case 'emitido':
      return terminado(tipo)
    case 'cancelado':
      return 'Cancelaste este trámite. Si lo necesitas, puedes pedirlo de nuevo.'
    default:
      return estadoTramite(estado).ayuda
  }
}

function queSigue(tipo: string, estado: string) {
  switch (tipo) {
    case 'alta':
      return estado === 'pagado'
        ? 'Recibimos tu pago. Ahora personal de Catastro visitará tu terreno para medirlo; la fecha y la hora te llegan por correo y aparecen abajo, en «Datos del trámite». Después, la Dirección autoriza el plano.'
        : `La Dirección de Catastro revisa el plano de tu terreno para registrarlo. ${TE_AVISAMOS}`
    case 'fusion':
    case 'subdivision':
      return estado === 'pagado'
        ? `Recibimos tu pago. Ahora Catastro dibuja en el mapa ${tipo === 'fusion' ? 'cómo queda el predio unido' : 'los lotes nuevos'} y después la Dirección lo autoriza. ${TE_AVISAMOS}`
        : `La Dirección de Catastro revisa el plano para autorizarlo. ${TE_AVISAMOS}`
    case 'cambio_propietario':
      return estado === 'en_controversia'
        ? `El dueño actual del predio se opuso al cambio. La Dirección de Catastro revisa el caso y decide. ${TE_AVISAMOS}`
        : `Recibimos tu pago. Le avisamos al dueño actual del predio: tiene 15 días hábiles para oponerse si no lo vendió. Si no se opone, la Dirección autoriza el cambio. ${TE_AVISAMOS}`
    case 'baja':
      return `La Dirección de Catastro revisa la baja para autorizarla. ${TE_AVISAMOS}`
    case 'no_adeudo':
      return `Tu constancia se está preparando; si hace falta, la firma la Dirección. ${TE_AVISAMOS}`
    default:
      return estado === 'pagado'
        ? `Recibimos tu pago. Catastro prepara tu documento y después lo firma la Dirección. ${TE_AVISAMOS}`
        : `Tu documento espera la firma de la Dirección de Catastro. ${TE_AVISAMOS}`
  }
}

function terminado(tipo: string) {
  switch (tipo) {
    case 'alta':
      return 'Listo: tu terreno quedó registrado con su clave catastral. Lo encuentras en «Mis predios».'
    case 'fusion':
      return 'Listo: tus predios quedaron unidos en uno solo. Lo encuentras en «Mis predios».'
    case 'subdivision':
      return 'Listo: tu predio quedó dividido en lotes. Los encuentras en «Mis predios».'
    case 'cambio_propietario':
      return 'Listo: el predio ya está a nombre del nuevo propietario.'
    case 'baja':
      return 'Listo: el predio quedó dado de baja del padrón.'
    case 'predial':
      return 'Listo: tu pago quedó registrado. Tu recibo está abajo.'
    default:
      return 'Listo: tu documento está más abajo, en este expediente. Descárgalo cuando quieras.'
  }
}

/** DIO-11: lo obligatorio está entregado y nada rechazado ni vencido; es la misma regla con la que la API deja enviar a revisión. */
export const expedienteCompleto = (requisitos: { obligatorio: boolean; documento?: { estado: string } | null }[]) =>
  requisitos.every((r) => (r.documento ? r.documento.estado !== 'rechazado' && !(r.obligatorio && r.documento.estado === 'vencido') : !r.obligatorio))

/** #685: todos los documentos obligatorios ya están aprobados (a mano o solos); lo que sigue es la captura. */
export const expedienteAprobado = (requisitos: { obligatorio: boolean; documento?: { estado: string } | null }[]) =>
  requisitos.every((r) => !r.obligatorio || ['aprobado_automatico', 'aprobado_manual'].includes(r.documento?.estado ?? ''))

/** Estados del documento (RF-DOC-02), como los ve quien consulta el expediente. */
export const ESTADOS_DOCUMENTO: Record<string, { etiqueta: string; tono: Tono }> = {
  // #635: subido, pero el expediente todavía no se envía a revisión. #857: «Sin enviar» hacía creer que ya estaba.
  pendiente: { etiqueta: 'Listo · falta enviar', tono: 'neutro' },
  validando: { etiqueta: 'Validando', tono: 'info' },
  en_revision_manual: { etiqueta: 'En revisión', tono: 'info' },
  aprobado_automatico: { etiqueta: 'Aprobado', tono: 'exito' },
  aprobado_manual: { etiqueta: 'Aprobado', tono: 'exito' },
  rechazado: { etiqueta: 'Rechazado', tono: 'error' },
  vencido: { etiqueta: 'Vencido', tono: 'error' },
}

const POR_REVISAR = ['pendiente', 'validando', 'en_revision_manual']
const NO_ENTREGADO = ['rechazado', 'vencido']

/**
 * #1049: lo que el Gestor manda junto al solicitante al terminar la revisión: los documentos rechazados y los
 * obligatorios que faltan. `null` mientras quede algo por revisar o si no hay nada que corregir; es la misma regla con
 * la que la API deja enviar las observaciones (`Documentos.Situacion`).
 */
export function observacionesPorEnviar(requisitos: { nombre: string; obligatorio: boolean; documento?: { estado: string } | null }[]) {
  if (requisitos.some((r) => POR_REVISAR.includes(r.documento?.estado ?? ''))) return null
  const corregir = requisitos.filter((r) => r.documento?.estado === 'rechazado' || (r.obligatorio && (!r.documento || NO_ENTREGADO.includes(r.documento.estado))))
  return corregir.length > 0 ? corregir.map((r) => r.nombre) : null
}
