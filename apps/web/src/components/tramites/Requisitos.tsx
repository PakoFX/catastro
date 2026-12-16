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
}: {
  folio: string
  requisitos: RequisitoTramiteOutput[]
  acciones?: (r: RequisitoTramiteOutput) => ReactNode
}) {
  return (
    <ul className="flex flex-col divide-y divide-border">
      {requisitos.map((r) => {
        const d = r.documento
        const estado = d ? (ESTADOS_DOCUMENTO[d.estado] ?? { etiqueta: d.estado, tono: 'neutro' as const }) : undefined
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
              {d?.anterior && d.estado !== 'rechazado' && (
                <p className="text-sd text-muted-foreground">
                  Subido el {formatoFecha(d.subido_en)}. Corrige el que se subió el {formatoFecha(d.anterior.subido_en)} y se rechazó
                  {d.anterior.motivo ? <> por: «{d.anterior.motivo}»</> : '.'}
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
                  {r.obligatorio ? 'Falta anexar' : 'Opcional · sin anexar'}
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
