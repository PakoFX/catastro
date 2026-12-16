import type { AvisoCaso } from '@/lib/api/modelos'
import { TIPOS_TRAMITE } from '@/lib/tramites'

/** Los trámites que el Gestor traza en el mapa después del pago. */
export const MOVIMIENTOS_CON_TRAZO = ['alta', 'fusion', 'subdivision']

/** Kat: al Gestor no le sirve saber que un trámite terminó (emitido, rechazado, cancelado): ya no tiene nada que hacer. */
export const esAvisoFinal = (aviso: AvisoCaso) => ['emitido', 'rechazado', 'cancelado'].includes(aviso.evento ?? '')

/** #1093: título y detalle de cada aviso de la campana del personal. */
export function textoAviso(aviso: AvisoCaso): { titulo: string; detalle: string | null | undefined } {
  const tipo = TIPOS_TRAMITE[aviso.tipo] ?? aviso.tipo
  const motivo = aviso.motivo ? ` Motivo: ${aviso.motivo}` : ''
  switch (aviso.evento) {
    case 'pagado':
      // Kat: en un movimiento, lo que sigue es trazar; el aviso abre el mapa de la orden (o el expediente si falta la visita).
      if (aviso.tipo === 'alta') return { titulo: 'Pago confirmado: falta la visita y el trazo', detalle: `${tipo} · el solicitante ya pagó; visita el predio y trázalo.` }
      if (MOVIMIENTOS_CON_TRAZO.includes(aviso.tipo)) return { titulo: 'Ya puedes trazar', detalle: `${tipo} · el solicitante ya pagó; abre el mapa y traza el predio.` }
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
