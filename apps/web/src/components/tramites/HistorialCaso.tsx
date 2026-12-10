import { useQuery } from '@tanstack/react-query'

import { Panel } from '@/components/datos/Panel'
import { getCasoTramiteQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { MovimientoCasoOutput } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

const nadie = 'un Gestor que ya no está'

/** Qué pasó con el caso, en una frase. */
function frase(m: MovimientoCasoOutput) {
  switch (m.tipo) {
    case 'tomar':
      return `${m.por ?? m.a ?? 'Un Gestor'} tomó el caso.`
    case 'soltar':
      return `${m.de ?? 'El Gestor'} soltó el caso.`
    case 'reparto':
      return `Reparto automático: nadie lo tomó en un día hábil y pasó a ${m.a ?? nadie}.`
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
 * Solo el personal lo ve (la API manda `movimientos: null` a los demás). No es la línea del tiempo del trámite.
 */
export function HistorialCaso({ folio }: { folio: string }) {
  const movimientos = useQuery(getCasoTramiteQueryOptions(folio)).data?.data.movimientos
  if (!movimientos?.length) return null
  return (
    <Panel titulo="Historial del caso">
      <ol className="flex flex-col gap-3">
        {movimientos.map((m, i) => (
          <li key={`${m.creado_en}-${i}`} className="flex flex-col gap-0.5 border-l-2 border-border pl-3">
            <span className="text-b1">{frase(m)}</span>
            {m.motivo && <span className="text-sd text-muted-foreground">Motivo: {m.motivo}</span>}
            <time dateTime={m.creado_en} className="text-sd text-muted-foreground">
              {formatoFecha(m.creado_en)}
            </time>
          </li>
        ))}
      </ol>
    </Panel>
  )
}
