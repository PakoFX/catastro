import { Panel } from '@/components/datos/Panel'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { pasosDelTramite } from '@/lib/pasos-tramite'
import { estadoTramite } from '@/lib/tramites'

import { BarraPasos } from './BarraPasos'

type Tramite = Pick<DetalleTramiteOutput, 'tipo' | 'estado' | 'requisitos'> & { eventos?: DetalleTramiteOutput['eventos'] }

const TRAZO: Record<string, string> = {
  alta: 'Te toca: programar la visita, visitar el predio y trazarlo; después el plano va a Dirección.',
  fusion: 'Te toca: trazar el predio fusionado y enviarlo a Dirección.',
  subdivision: 'Te toca: trazar los lotes nuevos y enviarlos a Dirección.',
}

/**
 * #1174: lo que ve el caso de los cobros de un movimiento: el estado de la propuesta (`por_autorizar`, `pendiente`,
 * `cancelada` si la devolvieron…) y si quien mira es quien los autoriza (el Director).
 */
export type CobrosCaso = { propuesta?: string | null; autoriza?: boolean }

/** Qué falta y quién lo tiene, en una frase para el Gestor, según el paso real de cada tipo de trámite. */
export function queFalta(t: Tramite, cobros: CobrosCaso = {}): string {
  const porRevisar = t.requisitos.filter((r) => ['validando', 'en_revision_manual'].includes(r.documento?.estado ?? '')).length
  const sinEntregar = t.requisitos.filter((r) => r.obligatorio && (!r.documento || ['rechazado', 'vencido'].includes(r.documento.estado))).length
  const docs = (n: number) => `${n} documento${n === 1 ? '' : 's'}`
  const pagado = t.eventos?.some((e) => e.a === 'pagado') ?? false
  switch (t.estado) {
    case 'recibido':
      if (t.tipo === 'predial') return 'Espera al contribuyente: se está generando su orden de pago.'
      if (sinEntregar > 0) return `Espera al solicitante: le falta subir ${docs(sinEntregar)} obligatorio${sinEntregar === 1 ? '' : 's'} y enviar el expediente.`
      return t.tipo === 'no_adeudo'
        ? 'Espera al solicitante: falta que acepte la constancia con su código y la envíe a revisión.'
        : 'Espera al solicitante: ya subió lo obligatorio, falta que envíe el expediente.'
    case 'en_revision':
      if (porRevisar > 0) return `Te toca: revisar ${docs(porRevisar)} del expediente.`
      switch (t.tipo) {
        case 'alta': case 'fusion': case 'subdivision':
          // #1174: con los cobros propuestos ya no le toca al Gestor; al Director le toca decidir.
          if (cobros.propuesta === 'por_autorizar') {
            return cobros.autoriza ? 'Te toca: autorizar, devolver o rechazar los cobros propuestos.' : 'Espera a Dirección: autoriza los cobros propuestos.'
          }
          if (cobros.propuesta === 'pendiente') return 'Espera al solicitante: los cobros están autorizados, falta que pague.'
          if (cobros.propuesta === 'cancelada') return 'Te toca: corregir los cobros que devolvió Dirección y volver a proponerlos.'
          return 'Te toca: proponer los cobros; Dirección los autoriza y se abre el pago.'
        case 'baja': return 'Te toca: terminar la revisión; al aprobarla va directo a Dirección (sin cobro).'
        case 'cedula': return 'Te toca: terminar la revisión (aprobar o mandar observaciones).'
        case 'no_adeudo': return 'Te toca: terminar la revisión; se comprueba que el predio no deba predial.'
        default: return 'Te toca: terminar la revisión (aprobar o mandar observaciones).'
      }
    case 'observaciones': return 'Espera al solicitante: debe corregir lo observado y volver a enviarlo.'
    case 'por_pagar': return 'Espera al solicitante: falta que pague. Al confirmarse el pago sigue el siguiente paso.'
    case 'pagado':
      if (t.tipo === 'cedula') return 'Te toca: capturar la cédula y enviarla a firma.'
      if (t.tipo === 'no_adeudo') return 'Pago confirmado: si el predio no debe, la constancia se emite sola en un momento.'
      if (t.tipo === 'cambio_propietario') return 'Corre el plazo de oposición del dueño; al vencer, Dirección autoriza.'
      return TRAZO[t.tipo] ?? 'Pago confirmado: pasa a Dirección.'
    case 'por_autorizar':
      if (!pagado && ['alta', 'fusion', 'subdivision'].includes(t.tipo)) return 'Espera a Dirección: autoriza los cobros propuestos.'
      switch (t.tipo) {
        case 'cedula': return 'Espera a Dirección: el Director revisa y firma.'
        case 'no_adeudo': return 'Espera a Dirección: no salió sola (con adeudo o sin clave) y la firma el Director.'
        case 'alta': return 'Espera a Dirección: el Director autoriza el plano y el predio se activa con su clave.'
        case 'cambio_propietario': return 'Corre el plazo de oposición (15 días hábiles); al vencer y sin oposiciones, Dirección autoriza.'
        default: return 'Espera a Dirección: el Director autoriza el movimiento.'
      }
    case 'en_controversia': return 'Espera a Dirección: hay una oposición que resolver antes de autorizar.'
    case 'emitido': return 'Terminado: el trámite ya se emitió.'
    default: return `Terminado: ${estadoTramite(t.estado).etiqueta.toLowerCase()}.`
  }
}

/** Línea del tiempo del caso para el personal: en qué paso va el trámite y qué falta para terminarlo. */
export function AvanceCaso({ tramite: t, cobros }: { tramite: Tramite; cobros?: CobrosCaso }) {
  const pagado = t.eventos?.some((e) => e.a === 'pagado') ?? false
  const { nombres, deEste } = pasosDelTramite(t.tipo, t.estado, pagado)
  return (
    <Panel titulo="Avance del trámite">
      <BarraPasos pasos={nombres} deEste={deEste} etiqueta="Avance del caso" />
      <p role="status" className="text-b1"><span className="font-semibold">Qué falta: </span>{queFalta(t, cobros)}</p>
    </Panel>
  )
}
