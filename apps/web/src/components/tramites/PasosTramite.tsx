import { pasosDelTramite } from '@/lib/pasos-tramite'

import { BarraPasos } from './BarraPasos'

/** Barra de avance del trámite para el solicitante (prototipo Pago), con los pasos propios de su tipo. */
export function PasosTramite({ tipo, estado, pagado }: { tipo?: string; estado?: string; pagado: boolean }) {
  if (!tipo || !estado) return <BarraPasos pasos={[]} />
  const { nombres, deEste } = pasosDelTramite(tipo, estado, pagado)
  return <BarraPasos pasos={nombres} deEste={deEste} />
}
