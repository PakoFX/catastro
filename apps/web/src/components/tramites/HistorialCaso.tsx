import { useQuery } from '@tanstack/react-query'

import { getCasoTramiteQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { EventoTramiteOutput, MovimientoCasoOutput } from '@/lib/api/modelos'

import { LineaTiempo, pasosDeEventos } from './Historial'

const nadie = 'un Gestor que ya no está'

/** Qué pasó con el caso, en una frase. */
function frase(m: MovimientoCasoOutput) {
  switch (m.tipo) {
    case 'tomar':
      return `${m.por ?? m.a ?? 'Un Gestor'} tomó el caso.`
    case 'soltar':
      return `${m.de ?? 'El Gestor'} soltó el caso.`
    case 'pedir_soltar':
      return `${m.de ?? 'El Gestor'} pidió soltar el caso.`
    case 'rechazar_soltar':
      return `${m.por ?? 'El Director'} no aprobó que ${m.de ?? 'el Gestor'} soltara el caso; lo sigue llevando.`
    case 'reparto':
      return `Reparto automático: pasó a ${m.a ?? nadie}, el Gestor que menos casos había recibido en el mes.`
    case 'reasignar':
      // MIG-14 (#452): sin Gestor anterior es una asignación (Director o Administrador).
      return m.de ? `${m.por ?? 'El Director'} lo reasignó de ${m.de} a ${m.a ?? nadie}.` : `${m.por ?? 'El Director'} se lo asignó a ${m.a ?? nadie}.`
    case 'liberar':
      return `Volvió al reparto: ${m.de ?? 'su Gestor'} dejó de estar activo.`
    case 'devolver':
      return `${m.por ?? 'El Director'} lo devolvió${m.a ? ` a ${m.a}` : ''}.`
    case 'reenviar':
      return 'Volvió a esperar la autorización del Director.'
    default:
      return m.tipo
  }
}

/**
 * RF-CAS-01, RF-CAS-05 y RF-CAS-06 (ADR-0010): quién tomó, soltó, recibió o reasignó el caso, y por qué.
 * MIG-9 (#308): también cuándo el Director lo devolvió (con su motivo) y cuándo volvió a esperarlo.
 * #685: va en la misma línea del tiempo que los estados del trámite, ordenado por fecha (antes eran dos historiales).
 * Solo el personal recibe los movimientos (la API manda `movimientos: null` a los demás).
 */
export function HistorialConCaso({ folio, eventos }: { folio: string; eventos: EventoTramiteOutput[] }) {
  const movimientos = useQuery(getCasoTramiteQueryOptions(folio)).data?.data.movimientos ?? []
  const pasos = [
    ...pasosDeEventos(eventos),
    ...movimientos.map((m, i) => ({ clave: `m-${m.creado_en}-${i}`, titulo: frase(m), fecha: m.creado_en, quien: null, motivo: m.motivo && `Motivo: ${m.motivo}` })),
  ].sort((a, b) => Date.parse(a.fecha) - Date.parse(b.fecha))
  return <LineaTiempo pasos={pasos} />
}
