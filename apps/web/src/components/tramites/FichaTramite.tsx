import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE, estadoTramite } from '@/lib/tramites'

import { Historial } from './Historial'
import { Requisitos } from './Requisitos'

/** Detalle de un trámite. `children` = acciones según quien lo ve (cancelar, revisar…). */
export function FichaTramite({ tramite: t, children }: { tramite: DetalleTramiteOutput; children?: ReactNode }) {
  const estado = estadoTramite(t.estado)
  return (
    <>
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <p className="font-mono text-sd text-muted-foreground">{t.folio}</p>
          <h1 className="font-serif text-h1">{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</h1>
          <p className="text-b1 text-muted-foreground">
            {t.direccion} · <span className="font-mono">{formatoClave(t.clave)}</span>
          </p>
        </div>
        <Chip tono={estado.tono}>{estado.etiqueta}</Chip>
      </header>

      <p role="status" className="rounded-md bg-muted p-4 text-b1">
        {estado.ayuda} Fecha límite de atención: <strong>{formatoDia(t.fecha_limite)}</strong>.
      </p>

      <div className="grid gap-6 lg:grid-cols-[2fr_1fr]">
        <Panel titulo="Documentos requeridos">
          <Requisitos requisitos={t.requisitos} />
          <p className="mt-3 text-sd text-muted-foreground">La carga de documentos se habilita en la siguiente etapa del sistema.</p>
        </Panel>
        <div className="flex flex-col gap-6">
          <Panel titulo="Historial">
            <Historial eventos={t.eventos} />
          </Panel>
          <dl className="grid gap-2 text-sd">
            <div>
              <dt className="text-muted-foreground">A nombre de</dt>
              <dd className="font-semibold">{t.titular}</dd>
            </div>
            <div>
              <dt className="text-muted-foreground">Solicitado</dt>
              <dd className="font-semibold">{formatoFecha(t.fecha_solicitud)}</dd>
            </div>
          </dl>
          {children}
        </div>
      </div>
    </>
  )
}
