import { useQuery } from '@tanstack/react-query'

import { getCasoTramiteQueryOptions, getRevisionesDocumentosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { EventoTramiteOutput, MovimientoCasoOutput, DocumentoRevisionOutput } from '@/lib/api/modelos'
import { ESTADOS_DOCUMENTO } from '@/lib/tramites'

import { LineaTiempo, ordenarPasos, pasosDeEventos } from './Historial'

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

/** RF-DOC-07, #995: un documento aprobado, rechazado o con el rechazo deshecho (#859), en una frase. */
function fraseRevision(r: DocumentoRevisionOutput) {
  const resultado = r.resultado === 'en_revision_manual' ? 'rechazo deshecho' : (ESTADOS_DOCUMENTO[r.resultado]?.etiqueta ?? r.resultado).toLowerCase()
  return `${r.nombre}: ${resultado}.`
}

/**
 * RF-CAS-01, RF-CAS-05 y RF-CAS-06 (ADR-0010): quién tomó, soltó, recibió o reasignó el caso, y por qué.
 * MIG-9 (#308): también cuándo el Director lo devolvió (con su motivo) y cuándo volvió a esperarlo.
 * #685: va en la misma línea del tiempo que los estados del trámite, ordenado por fecha (antes eran dos historiales).
 * Solo el personal recibe los movimientos (la API manda `movimientos: null` a los demás).
 * #995: con `conRevisiones` (quien ve todo), cada documento aprobado o rechazado entra a la misma línea, con quién,
 * cuándo y el motivo; ya no va en un recuadro aparte.
 */
export function HistorialConCaso({ folio, eventos, conRevisiones = false }: { folio: string; eventos: EventoTramiteOutput[]; conRevisiones?: boolean }) {
  const movimientos = useQuery(getCasoTramiteQueryOptions(folio)).data?.data.movimientos ?? []
  const revisiones = useQuery({ ...getRevisionesDocumentosQueryOptions(folio), enabled: conRevisiones }).data?.data ?? []
  // #1070: a la misma hora (misma operación), primero la revisión del documento que causa el cambio, luego el estado
  // del trámite y al final el movimiento del caso (el reparto llega al entrar a revisión).
  const pasos = ordenarPasos([
    (conRevisiones ? revisiones : []).map((r, i) => ({
      clave: `r-${r.documento_id}-${r.revisado_en}-${i}`, titulo: fraseRevision(r), fecha: r.revisado_en, quien: r.revisor, motivo: r.motivo && `Motivo: ${r.motivo}`,
    })),
    pasosDeEventos(eventos),
    movimientos.map((m, i) => ({ clave: `m-${m.creado_en}-${i}`, titulo: frase(m), fecha: m.creado_en, quien: null, motivo: m.motivo && `Motivo: ${m.motivo}` })),
  ])
  return <LineaTiempo pasos={pasos} />
}
