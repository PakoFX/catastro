import { useQuery } from '@tanstack/react-query'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import { Skeleton } from '@/components/ui/skeleton'
import { getRevisionesDocumentosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoFecha } from '@/lib/formato'
import { ESTADOS_DOCUMENTO } from '@/lib/tramites'

/** RF-DOC-07: quién aprobó o rechazó cada documento, cuándo y por qué. Solo personal con `tramite:ver:todos`. */
export function RevisionesDocumento({ folio }: { folio: string }) {
  const consulta = useQuery(getRevisionesDocumentosQueryOptions(folio))

  if (consulta.isPending) {
    return (
      <Panel titulo="Revisión de documentos">
        <Skeleton className="h-24 w-full" />
      </Panel>
    )
  }

  if (consulta.isError) {
    return (
      <Panel titulo="Revisión de documentos">
        <p className="text-sd text-muted-foreground">No se pudo cargar el historial de revisiones.</p>
      </Panel>
    )
  }

  const revisiones = consulta.data.data
  return (
    <Panel titulo="Revisión de documentos">
      {revisiones.length === 0 ? (
        <p className="text-sd text-muted-foreground">Todavía no hay aprobaciones ni rechazos manuales.</p>
      ) : (
        <ol className="flex flex-col gap-3">
          {revisiones.map((r, i) => {
            // #859: en el historial, volver a revisión es un rechazo deshecho.
            const estado = r.resultado === 'en_revision_manual'
              ? { etiqueta: 'Rechazo deshecho', tono: 'info' as const }
              : ESTADOS_DOCUMENTO[r.resultado] ?? { etiqueta: r.resultado, tono: 'neutro' as const }
            return (
              <li key={`${r.documento_id}-${r.revisado_en}-${i}`} className="border-b pb-3 last:border-0 last:pb-0">
                <div className="flex flex-wrap items-center gap-2">
                  <p className="text-b1 font-semibold">{r.nombre}</p>
                  <Chip tono={estado.tono}>{estado.etiqueta}</Chip>
                </div>
                <p className="text-sd text-muted-foreground">
                  <span className="font-mono">{r.clave}</span> · {r.revisor}
                </p>
                <p className="text-sd text-muted-foreground">
                  Subido {formatoFecha(r.subido_en)} · Revisado {formatoFecha(r.revisado_en)}
                </p>
                {r.motivo && <p className="mt-1 text-sd">{r.motivo}</p>}
              </li>
            )
          })}
        </ol>
      )}
    </Panel>
  )
}
