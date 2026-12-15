import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import type { DetalleTramiteOutput, RequisitoTramiteOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { ESTADOS_DOCUMENTO, TIPOS_TRAMITE, estadoTramite } from '@/lib/tramites'
import { cn } from '@/lib/utils'

import { AcuseRecibo } from './AcuseRecibo'
import { AltaDeclarada } from './AltaDeclarada'
import { DocumentoEmitido } from './DocumentoEmitido'
import { Historial } from './Historial'
import { PredialConsultado } from './PredialConsultado'
import { Requisitos } from './Requisitos'

/** RF-TRA-03 (#677): los trámites que pide alguien llevan acuse (la misma lista que `LlevaAcuse` en la API). */
const TIPOS_CON_ACUSE = new Set(['cedula', 'no_adeudo', 'alta', 'cambio_propietario', 'fusion', 'subdivision', 'baja'])

/**
 * Detalle de un trámite. `children` = acciones del trámite según quien lo ve (cancelar…);
 * `accionesDocumento` = lo que puede hacer en cada renglón del expediente (subir, revisar);
 * `envioExpediente` = acción del solicitante, arriba de la columna del Historial (#1048);
 * `ayuda` = texto del aviso de arriba cuando el del estado no basta;
 * `responsables` = renglones extra de la ficha que solo ve el personal (quién autorizó).
 * #685, para el personal: `barra` = estado, plazo, responsable y acciones del caso, arriba; `historial` = una sola
 * línea del tiempo en lugar de la de estados; `captura` = un formulario largo que va en su propia pestaña, junto al
 * expediente, en vez de debajo de todo.
 */
export function FichaTramite({
  tramite: t,
  ayuda,
  accionesDocumento,
  envioExpediente,
  responsables,
  trabajo,
  barra,
  historial,
  captura,
  audiencia = 'solicitante',
  children,
}: {
  tramite: DetalleTramiteOutput
  ayuda?: string
  accionesDocumento?: (r: RequisitoTramiteOutput) => ReactNode
  envioExpediente?: ReactNode
  responsables?: ReactNode
  trabajo?: ReactNode
  barra?: ReactNode
  historial?: ReactNode
  captura?: { titulo: string; contenido: ReactNode; primero?: boolean }
  audiencia?: 'solicitante' | 'personal'
  children?: ReactNode
}) {
  const delEstado = estadoTramite(t.estado)
  const estado = ayuda ? { ...delEstado, ayuda } : delEstado
  const direccion = t.direccion?.trim()
  const clave = t.clave?.trim()
  const personal = audiencia === 'personal'
  const acuse = TIPOS_CON_ACUSE.has(t.tipo) && <AcuseRecibo folio={t.folio} />
  const datosSolicitud = (
    <Panel titulo="Datos de la solicitud">
      <dl className="grid gap-2 text-sd @xl:grid-cols-2">
        <div>
          <dt className="text-muted-foreground">A nombre de</dt>
          <dd className="font-semibold">{t.titular}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">Solicitado</dt>
          <dd className="font-semibold">{formatoFecha(t.fecha_solicitud)}</dd>
        </div>
        {responsables}
      </dl>
    </Panel>
  )
  const lineaTiempo = (
    <Panel titulo="Historial">
      {personal && historial && t.requisitos.length > 0 && (
        <details className="min-w-0 rounded-lg border p-3">
          <summary className="cursor-pointer font-semibold">Documentos y observaciones ({t.requisitos.length})</summary>
          <ul className="mt-2 divide-y">
            {t.requisitos.map(({ clave, nombre, documento }) => (
              <li key={clave} className="py-2 wrap-anywhere text-sd">
                <strong>{nombre}</strong> · {documento ? ESTADOS_DOCUMENTO[documento.estado]?.etiqueta ?? 'Anexado' : 'Sin anexar'}
                {documento?.motivo_rechazo && <span className="block text-destructive">Observación: {documento.motivo_rechazo}</span>}
              </li>
            ))}
          </ul>
        </details>
      )}
      {historial ?? <Historial eventos={t.eventos} />}
    </Panel>
  )
  const expediente = (
    <Panel titulo="Expediente">
      {t.requisitos.length > 0 ? (
        <Requisitos folio={t.folio} requisitos={t.requisitos} acciones={accionesDocumento} />
      ) : (
        <p className="pb-3">Este trámite no pide documentos.</p>
      )}
      <PredialConsultado predial={t.predial} />
      {t.requisitos.length > 0 && <p className="mt-3 text-sd text-muted-foreground">PDF, JPG o PNG de hasta 15 MB.</p>}
    </Panel>
  )
  return (
    <>
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <p className="font-mono text-sd text-muted-foreground">{t.folio}</p>
          <h1 className="font-serif text-h1">{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</h1>
          {(direccion || clave) && (
            <p className="wrap-anywhere text-b1 text-muted-foreground">
              {direccion}{direccion && clave && ' · '}{clave && <span className="font-mono">{formatoClave(clave)}</span>}
            </p>
          )}
        </div>
        <Chip tono={estado.tono}>{estado.etiqueta}</Chip>
      </header>

      <div className="rounded-md bg-card p-4 inset-ring inset-ring-border">
        <p role={envioExpediente ? undefined : 'status'} className={cn('text-b1', !envioExpediente && 'min-h-[3lh] sm:min-h-0')}>
          {!envioExpediente && `${estado.ayuda} `}
          Fecha límite de atención: <strong>{formatoDia(t.fecha_limite)}</strong>.
          <span className="mt-1 block text-sd text-muted-foreground">
            El plazo cuenta solo días hábiles: no cuenta sábados, domingos ni días inhábiles.
          </span>
        </p>
      </div>

      {barra}

      {/* El personal conserva la captura junto al expediente y su historial de revisiones. */}
      {/* #1048: el envío va arriba a la derecha, sobre el Historial; en teléfono, antes del expediente (b60940f2). */}
      <div className="grid items-start gap-6 md:grid-cols-[minmax(0,2fr)_minmax(0,1fr)] md:grid-rows-[auto_1fr]">
        {envioExpediente && <div className="min-w-0 md:col-start-2 md:row-start-1">{envioExpediente}</div>}
        <div className="@container flex min-w-0 flex-col gap-6 md:col-start-1 md:row-span-2 md:row-start-1">
          {!personal && datosSolicitud}
          {!personal && acuse}
          {captura ? (
            // forceMount: lo capturado no se pierde al cambiar de pestaña.
            <Tabs defaultValue={captura.primero ? 'captura' : 'expediente'}>
              <TabsList aria-label="Expediente y captura">
                <TabsTrigger value="expediente">Expediente</TabsTrigger>
                <TabsTrigger value="captura">{captura.titulo}</TabsTrigger>
              </TabsList>
              <TabsContent value="expediente" forceMount className="data-[state=inactive]:hidden">
                {expediente}
              </TabsContent>
              <TabsContent value="captura" forceMount className="data-[state=inactive]:hidden">
                {captura.contenido}
              </TabsContent>
            </Tabs>
          ) : t.tipo === 'predial' ? (
            <Panel titulo="Predial">
              <p>{audiencia === 'personal'
                ? 'Este pago no requiere documentos. Al confirmarse, se abonan los bimestres y se genera el recibo.'
                : 'No necesitas subir documentos. Cuando se confirme el pago, verás los bimestres pagados y tu recibo.'}</p>
            </Panel>
          ) : (
            expediente
          )}
          {personal ? lineaTiempo : t.alta && <AltaDeclarada alta={t.alta} audiencia={audiencia} />}
          {trabajo}
        </div>
        <div className="@container flex min-w-0 flex-col gap-6 md:col-start-2">
          {personal ? datosSolicitud : lineaTiempo}
          {personal && t.alta && <AltaDeclarada alta={t.alta} audiencia={audiencia} />}
          {children}
          {t.estado === 'emitido' && (t.tipo === 'cedula' || t.tipo === 'no_adeudo') && (
            <div id="documento-emitido" className="scroll-mt-24">
              <DocumentoEmitido folio={t.folio} tipo={t.tipo} audiencia={audiencia} />
            </div>
          )}
          {personal && acuse}
        </div>
      </div>
    </>
  )
}
