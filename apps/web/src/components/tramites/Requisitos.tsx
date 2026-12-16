import { FileText } from 'lucide-react'
import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { getArchivoDocumentoUrl } from '@/lib/api/endpoints/tramites/tramites'
import type { RequisitoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'
import { ESTADOS_DOCUMENTO } from '@/lib/tramites'

/** Expediente del trámite (RF-DOC-01/02). `acciones` pinta lo que cada quien puede hacer por renglón. */
export function Requisitos({
  folio,
  requisitos,
  acciones,
  cerrado = false,
}: {
  folio: string
  requisitos: RequisitoTramiteOutput[]
  acciones?: (r: RequisitoTramiteOutput) => ReactNode
  /** #921: el trámite ya no sigue (vencido, cancelado, rechazado): lo que no se envió no se pinta como pendiente. */
  cerrado?: boolean
}) {
  return (
    <ul className="flex flex-col divide-y divide-border">
      {requisitos.map((r) => {
        const d = r.documento
        const sinEnviar = cerrado && d?.estado === 'pendiente'
        const estado = !d ? undefined : sinEnviar ? { etiqueta: 'No se envió', tono: 'neutro' as const } : (ESTADOS_DOCUMENTO[d.estado] ?? { etiqueta: d.estado, tono: 'neutro' as const })
        return (
          <li key={r.clave} className="flex flex-wrap items-start gap-3 py-3">
            <FileText className="mt-0.5 size-5 shrink-0 text-muted-foreground" aria-hidden />
            <div className="min-w-[min(100%,12rem)] flex-1 wrap-anywhere">
              <p className="text-b1">
                {r.nombre}
                {!r.obligatorio && <span className="text-muted-foreground"> (opcional)</span>}
              </p>
              {r.condicion && <p className="text-sd text-muted-foreground">{r.condicion}</p>}
              {/* #918: lo ya entregado no se vuelve a pedir; el Gestor lo revisa en este trámite. */}
              {d?.de_mi_identidad && (
                <p className="text-sd text-muted-foreground">Ya lo entregaste en «Mi identidad». El Gestor comprobará su vigencia en este trámite.</p>
              )}
              {d?.tomado_de && (
                <p className="text-sd text-muted-foreground">Ya lo entregaste en el trámite {d.tomado_de}. El Gestor lo revisará en este trámite.</p>
              )}
              {d && (
                <a href={getArchivoDocumentoUrl(folio, d.id)} target="_blank" rel="noreferrer" className="text-sd font-semibold text-primary underline">
                  Ver archivo<span className="sr-only"> de {r.nombre} (se abre en otra pestaña)</span>
                </a>
              )}
              {/* #858: el archivo nuevo junto al motivo del que vino a corregir. */}
              {/* #921: solo mientras espera revisión; ya aprobado, el rechazo de antes no importa y confunde. */}
              {d?.anterior && !cerrado && ['pendiente', 'validando', 'en_revision_manual'].includes(d.estado) && (
                <p className="text-sd text-muted-foreground">
                  El anterior se rechazó{d.anterior.motivo ? <> por: «{d.anterior.motivo}»</> : ''}. Este es el corregido,
                  subido el {formatoFecha(d.subido_en)}
                </p>
              )}
              {d?.motivo_rechazo && (
                // #1121: solo «Motivo:» va en negritas y en rojo; el texto, en el color normal para que se lea bien.
                <p className="text-sd text-foreground">
                  <strong className="text-destructive">Motivo:</strong> {d.motivo_rechazo}
                </p>
              )}
            </div>
            <div className="flex max-w-full flex-wrap items-center justify-end gap-2">
              {estado ? (
                <Chip tono={estado.tono} tamano="chico">
                  {estado.etiqueta}
                </Chip>
              ) : (
                <Chip tono={r.obligatorio ? 'aviso' : 'neutro'} tamano="chico">
                  {cerrado ? 'No se anexó' : r.obligatorio ? 'Falta anexar' : 'Opcional · sin anexar'}
                </Chip>
              )}
              {acciones?.(r)}
            </div>
          </li>
        )
      })}
    </ul>
  )
}
