import { Link } from '@tanstack/react-router'
import { ArrowRight, MapPin } from 'lucide-react'
import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import type { DetalleTramiteOutput, RequisitoTramiteOutput } from '@/lib/api/modelos'
import { tipoServicio } from '@/lib/fichas-servicios'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE, ayudaSolicitante, estadoTramite } from '@/lib/tramites'
import { cn } from '@/lib/utils'

import { AcuseRecibo } from './AcuseRecibo'
import { SITUACION_PREDIO } from './PredioDelTramite'
import { AltaDeclarada } from './AltaDeclarada'
import { DocumentoEmitido } from './DocumentoEmitido'
import { Historial } from './Historial'
import { PasosTramite } from './PasosTramite'
import { PredialConsultado } from './PredialConsultado'
import { Requisitos } from './Requisitos'

/** RF-TRA-03 (#677): los trámites que pide alguien llevan acuse (la misma lista que `LlevaAcuse` en la API). */
const TIPOS_CON_ACUSE = new Set(['cedula', 'no_adeudo', 'alta', 'cambio_propietario', 'fusion', 'subdivision', 'baja'])

/** Estados terminados donde no se muestra el acceso rápido al mapa (los emitidos llevan su propio aviso). */
const ESTADOS_CERRADOS = new Set(['emitido', 'cancelado', 'rechazado', 'vencido'])

/**
 * Un movimiento del predio ya emitido no entrega un documento para descargar: se dice qué quedó y se lleva al predio
 * (la gente no siempre sabe que lo ve en Mis predios).
 */
const MOVIMIENTO_EMITIDO: Record<string, string> = {
  alta: 'Tu predio quedó registrado y ya tiene su clave catastral.',
  cambio_propietario: 'El cambio quedó registrado: el predio ya está a tu nombre.',
  fusion: 'La fusión quedó registrada: tus predios ya son uno solo, con su clave catastral.',
  subdivision: 'La subdivisión quedó registrada: cada lote ya tiene su propia clave catastral y el predio original se dio de baja.',
  baja: 'La baja quedó registrada: el predio salió del padrón y su historial se conserva.',
}

function EnlacePredioMapa({
  predio,
  variant = 'default',
  children,
}: {
  predio?: string | null
  variant?: 'default' | 'outline'
  children: ReactNode
}) {
  return (
    <Button variant={variant} asChild>
      <Link to="/mis-predios" search={predio ? { predio } : {}}>
        <MapPin aria-hidden /> {children}
      </Link>
    </Button>
  )
}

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
  const personal = audiencia === 'personal'
  // #921: quien lo pidió lee qué sigue según su tipo de trámite; el personal, lo de su bandeja.
  const estado = { ...delEstado, ayuda: ayuda ?? (personal ? delEstado.ayuda : ayudaSolicitante(t.tipo, t.estado)) }
  const cerrado = ESTADOS_CERRADOS.has(t.estado)
  const sinSeguir = cerrado && t.estado !== 'emitido'
  // #921: «puedes pedirlo de nuevo» lleva a la ficha del trámite, donde se vuelve a pedir.
  const deNuevo = !personal && sinSeguir && tipoServicio.safeParse(t.tipo).success ? tipoServicio.parse(t.tipo) : null
  // #921: el motivo del rechazo arriba, donde se lee primero; antes solo venía al final del Historial.
  const motivoRechazo = t.estado === 'rechazado' ? t.eventos.findLast((e) => e.a === 'rechazado')?.motivo : null
  const direccion = t.direccion?.trim()
  const clave = t.clave?.trim()
  const movimientoListo = !personal && t.estado === 'emitido' ? MOVIMIENTO_EMITIDO[t.tipo] : undefined
  const predioEnMapa = !personal && t.predio_uuid && !ESTADOS_CERRADOS.has(t.estado) ? t.predio_uuid : null
  // RF-TRA-03: el acuse se firma al enviar el expediente a revisión, con los documentos que lleva; antes no existe.
  const acuse = TIPOS_CON_ACUSE.has(t.tipo) && t.estado !== 'recibido' && <AcuseRecibo folio={t.folio} />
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
      {historial ?? <Historial eventos={t.eventos} />}
    </Panel>
  )
  const expediente = (
    <Panel titulo="Expediente">
      {t.requisitos.length > 0 ? (
        <Requisitos folio={t.folio} requisitos={t.requisitos} acciones={accionesDocumento} cerrado={sinSeguir} />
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
          {/* #1116: si ya no es suyo, la clave y la dirección son las guardadas en el trámite; aquí, por qué. */}
          {t.predio_situacion && SITUACION_PREDIO[t.predio_situacion] && (
            <p className="text-sd text-muted-foreground">{SITUACION_PREDIO[t.predio_situacion]}</p>
          )}
        </div>
        <Chip tono={estado.tono}>{estado.etiqueta}</Chip>
      </header>

      <div className="rounded-md bg-card p-4 inset-ring inset-ring-border">
        {/* Terminado un movimiento, el aviso con el enlace al predio va en lugar del texto y de la fecha límite. */}
        {movimientoListo ? (
          <div className="flex flex-wrap items-center justify-between gap-3">
            <p role="status" className="text-b1 font-semibold">{movimientoListo}</p>
            {/* La subdivisión, la fusión y la baja cambian el predio: se ven todos; el alta y el cambio, ese predio. */}
            <EnlacePredioMapa predio={['alta', 'cambio_propietario'].includes(t.tipo) ? t.predio_uuid : undefined}>
              {['alta', 'cambio_propietario'].includes(t.tipo) && t.predio_uuid ? 'Ver el predio' : 'Ver mis predios'}
            </EnlacePredioMapa>
          </div>
        ) : (
          <div className="flex flex-wrap items-center justify-between gap-3">
          <p role={envioExpediente ? undefined : 'status'} className={cn('text-b1', !envioExpediente && 'min-h-[3lh] sm:min-h-0')}>
            {!envioExpediente && `${estado.ayuda} `}
            {motivoRechazo && <span className="mt-1 block"><strong className="text-destructive">Motivo:</strong> {motivoRechazo}</span>}
            {/* #921: terminado, la fecha límite ya no dice nada y confunde a quien lo pidió. */}
            {deNuevo && (
              <Button asChild className="mt-3 flex w-fit">
                <Link to="/servicios/$tipo" params={{ tipo: deNuevo }}>Pedirlo de nuevo <ArrowRight aria-hidden /></Link>
              </Button>
            )}
            {(personal || !cerrado) && (
              <>
                Fecha límite de atención: <strong>{formatoDia(t.fecha_limite)}</strong>.
                <span className="mt-1 block text-sd text-muted-foreground">
                  El plazo cuenta solo días hábiles: no cuenta sábados, domingos ni días inhábiles.
                </span>
              </>
            )}
          </p>
          {predioEnMapa && (
            <EnlacePredioMapa predio={predioEnMapa} variant="outline">
              Ver mi predio en el mapa
            </EnlacePredioMapa>
          )}
          </div>
        )}
      </div>

      {/* #921: quien lo pidió ve en qué paso va y cuántos faltan, no solo en la página de pago. Mientras sube su
          expediente no va: en teléfono empujaría «Enviar a revisión» fuera de la pantalla (#991). */}
      {!personal && !envioExpediente && t.tipo !== 'predial' && !['rechazado', 'vencido', 'cancelado'].includes(t.estado) && (
        <PasosTramite tipo={t.tipo} estado={t.estado} pagado={t.eventos.some((e) => e.a === 'pagado')} />
      )}

      {barra}

      {/* El personal conserva la captura junto al expediente y su historial de revisiones. */}
      {/* #1048: el envío va arriba a la derecha, sobre el Historial; en teléfono, antes del expediente (b60940f2). */}
      <div className="grid items-start gap-6 md:grid-cols-[minmax(0,2fr)_minmax(0,1fr)] md:grid-rows-[auto_1fr]">
        {envioExpediente && <div className="min-w-0 md:col-start-2 md:row-start-1">{envioExpediente}</div>}
        <div className="@container flex min-w-0 flex-col gap-6 md:col-start-1 md:row-span-2 md:row-start-1">
          {!personal && datosSolicitud}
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
          {/* Debajo del Historial: el acuse es la constancia de lo que se envió. */}
          {!personal && acuse}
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
