import type { AvisoCaso } from '@/lib/api/modelos'
import { TIPOS_TRAMITE } from '@/lib/tramites'

/** #1093: título y detalle de cada aviso de la campana del personal. */
export function textoAviso(aviso: AvisoCaso): { titulo: string; detalle: string | null | undefined } {
  const tipo = TIPOS_TRAMITE[aviso.tipo] ?? aviso.tipo
  const motivo = aviso.motivo ? ` Motivo: ${aviso.motivo}` : ''
  switch (aviso.evento) {
    case 'pagado':
      return { titulo: 'Pago confirmado', detalle: `${tipo} · el solicitante ya pagó; sigue con el trámite.` }
    case 'devuelto':
      return { titulo: 'El Director devolvió el caso', detalle: `${tipo} · ${aviso.por ?? 'El Director'} lo regresó para corregirlo.${motivo}` }
    case 'cobros_autorizados':
      return { titulo: 'Cobros autorizados', detalle: `${tipo} · ${aviso.por ?? 'El Director'} autorizó los cobros que propusiste.` }
    case 'cobros_devueltos':
      return { titulo: 'Cobros devueltos', detalle: `${tipo} · ${aviso.por ?? 'El Director'} devolvió los cobros que propusiste.${motivo}` }
    case 'oposicion':
      return { titulo: 'Oposición presentada', detalle: `${tipo} · alguien se opuso. Revísala en el expediente.` }
    case 'emitido':
      return { titulo: 'Trámite emitido', detalle: `${tipo} · terminó.` }
    case 'rechazado':
      return { titulo: 'Trámite rechazado', detalle: `${tipo} · terminó sin proceder.${motivo}` }
    case 'cancelado':
      return { titulo: 'Trámite cancelado', detalle: `${tipo} · se canceló.${motivo}` }
  }
  if (aviso.documentos_corregidos) return { titulo: 'Correcciones enviadas', detalle: 'El solicitante envió las correcciones. Abre el expediente para revisarlas.' }
  if (aviso.urgente) return { titulo: 'Caso urgente', detalle: null }
  if (aviso.nuevo) return { titulo: 'Trámite nuevo', detalle: `${tipo} · ${aviso.recibido ? 'te tocó por reparto.' : 'está libre en la bandeja.'}` }
  if (aviso.soltar_rechazado) return { titulo: 'No se aprobó soltar el caso', detalle: aviso.motivo }
  return { titulo: aviso.recibido ? 'Caso asignado' : 'Cambio de asignación', detalle: aviso.motivo }
}
