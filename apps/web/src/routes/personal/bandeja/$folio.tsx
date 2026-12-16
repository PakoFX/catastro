import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, Link } from '@tanstack/react-router'
import { useEffect } from 'react'
import { z } from 'zod'
import { MapPinned } from 'lucide-react'

import { AvanceCaso } from '@/components/tramites/AvanceCaso'
import { CasoTramite, DatosCaso } from '@/components/tramites/CasoTramite'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { OrdenVentanilla } from '@/components/pagos/OrdenVentanilla'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { CancelarTramite } from '@/components/tramites/CancelarTramite'
import { CapturaCedula } from '@/components/tramites/CapturaCedula'
import { ConsultaIne } from '@/components/tramites/ConsultaIne'
import { CobrosMovimiento } from '@/components/tramites/CobrosMovimiento'
import { getCobrosTramiteQueryOptions } from '@/lib/api/endpoints/pagos/pagos'
import { FichaTramite } from '@/components/tramites/FichaTramite'
import { Responsables } from '@/components/tramites/Responsables'
import { FirmaDirector } from '@/components/tramites/FirmaDirector'
import { SubirDocumento } from '@/components/tramites/SubirDocumento'
import { DeshacerRechazo } from '@/components/tramites/DeshacerRechazo'
import { EnviarObservaciones } from '@/components/tramites/EnviarObservaciones'
import { RevisarDocumento } from '@/components/tramites/RevisarDocumento'
import { HistorialConCaso } from '@/components/tramites/HistorialCaso'
import { DecidirSoltarCaso } from '@/components/tramites/DecidirSoltarCaso'
import { ReasignarCaso } from '@/components/tramites/ReasignarCaso'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import {
  getBandejaQueryKey,
  getCasoTramiteQueryKey,
  getDetalleQueryKey,
  getDetalleQueryOptions,
  getRevisionesDocumentosQueryKey,
} from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { useMarcarLeido } from '@/lib/avisos'
import { PERMISOS_ORDENES } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'
import { AL_DIA, expedienteAprobado, observacionesPorEnviar } from '@/lib/tramites'
import { exigirPermiso } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/personal/bandeja/$folio')({
  // Kat: el aviso «Ya puedes trazar» llega con `trazar` y abre directo el mapa de la orden, si ya se puede trazar.
  validateSearch: z.object({ trazar: z.boolean().optional().catch(undefined) }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['tramite:ver:todos']),
  head: ({ params }) => ({ meta: [{ title: `${params.folio} · Backoffice Catastro` }] }),
  component: TramiteBandeja,
})

// Sin barra del caso (ya terminó): quién lo llevó va en los datos de la solicitud.
const CERRADOS = ['emitido', 'rechazado', 'vencido', 'cancelado']

const AYUDA_PERSONAL: Record<string, string> = {
  recibido: 'El expediente está en preparación.',
  en_revision: 'Expediente pendiente de revisión.',
  observaciones: 'En espera de correcciones del solicitante.',
  por_pagar: 'En espera de confirmación del pago.',
  pagado: 'El pago fue confirmado.',
  por_autorizar: 'En espera de autorización de Dirección.',
  emitido: 'Emisión registrada.',
  rechazado: 'El trámite fue rechazado.',
  vencido: 'Se agotó el plazo de atención.',
  cancelado: 'El trámite fue cancelado.',
}

function textoMapa(estado: string) {
  if (estado === 'abierta' || estado === 'en_trazo') return 'Trazar en el mapa'
  if (estado === 'por_autorizar') return 'Revisar el trazo en el mapa'
  return 'Ver el trazo en el mapa'
}

function TramiteBandeja() {
  const { folio } = Route.useParams()
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleQueryOptions(folio, { query: AL_DIA }))
  const sesion = useQuery(consultaSesion()).data?.data
  const permisos = sesion?.permisos ?? []
  const puedeVerTodo = permisos.includes('tramite:ver:todos')
  // #1051: abrir el trámite marca sus avisos como leídos.
  useMarcarLeido(folio, puedeVerTodo)
  const puedeRevisar = permisos.includes('documento:revisar:todos')
  const puedeFirmar = permisos.includes('cedula:firmar:todos')
  const exento = permisos.includes('movimiento:abrir:exento')
  const edita = permisos.includes('cedula:editar:todos')
  const propone = permisos.includes('cobro:proponer:todos')
  const autoriza = permisos.includes('cobro:autorizar:todos')
  const reasigna = permisos.includes('caso:reasignar:todos')
  const puedeVerOrden = PERMISOS_ORDENES.some((permiso) => permisos.includes(permiso))
  const t = detalle.data?.data
  const { trazar } = Route.useSearch()
  const navegar = Route.useNavigate()
  const ordenId = t?.orden?.id
  const porTrazar = !!t?.orden && ['abierta', 'en_trazo'].includes(t.orden.estado)
  useEffect(() => {
    if (trazar && puedeVerOrden && ordenId && porTrazar) void navegar({ to: '/personal/ordenes/$id', params: { id: ordenId }, search: { folio }, replace: true })
  }, [trazar, puedeVerOrden, ordenId, porTrazar, navegar, folio])
  // RF-MOV-10: el alta que abre el Gestor (bien municipal, ejido o institución). No basta con que pida el documento de
  // exento: el Gestor también puede pedirlo aparte en un alta ciudadana, y esa sí lleva cobros.
  const deOficio = !!t?.de_oficio
  // #1174: «Qué falta» sabe si los cobros ya esperan al Director (la misma consulta que usa la sección Cobros).
  const conCobros = (propone || autoriza) && !deOficio && ['alta', 'fusion', 'subdivision'].includes(t?.tipo ?? '')
  const cobros = useQuery({ ...getCobrosTramiteQueryOptions(folio), enabled: conCobros })
  // #1049: con todo revisado y algo que corregir, el Gestor manda las observaciones juntas.
  const porCorregir = puedeRevisar && t?.estado === 'en_revision' ? observacionesPorEnviar(t.requisitos) : null
  // #685: la captura de la cédula va en su propia pestaña, junto al expediente.
  const capturaCedula = !!t && (edita || puedeFirmar) && t.tipo === 'cedula' && !['recibido', 'observaciones', 'cancelado', 'vencido'].includes(t.estado)

  async function actualizar(nuevo: DetalleTramiteOutput) {
    queryClient.setQueryData(getDetalleQueryKey(folio), { ...detalle.data, data: nuevo })
    await refrescar()
  }

  /** Lo que depende del trámite: la bandeja, quién lleva el caso (revisar un documento lo asigna, #684) y las revisiones. */
  const refrescar = () =>
    Promise.all([
      queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getBandejaQueryKey()[0]) }),
      queryClient.invalidateQueries({ queryKey: getCasoTramiteQueryKey(folio) }),
      queryClient.invalidateQueries({ queryKey: getRevisionesDocumentosQueryKey(folio) }),
    ])

  /** #682, #706: otra persona se adelantó (409). */
  async function recargar() {
    const [r] = await Promise.all([detalle.refetch(), refrescar()])
    return r.data?.data
  }

  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-6">
      <EnlaceRegreso to="/personal/bandeja">Bandeja de trámites</EnlaceRegreso>
      {detalle.isError ? (
        <ErrorConsulta consulta={detalle} />
      ) : t ? (
        <FichaTramite
          tramite={t}
          ayuda={t.estado !== 'pagado' || !['alta', 'fusion', 'subdivision'].includes(t.tipo) ? AYUDA_PERSONAL[t.estado] : deOficio ? 'Sin cobro: falta trazar el predio y enviarlo a Dirección.' : t.tipo === 'alta' ? 'El pago fue confirmado: falta visitar el predio, trazarlo y enviarlo a Dirección.' : 'El pago fue confirmado: falta trazar el predio y enviarlo a Dirección.'}
          audiencia="personal"
          responsables={<Responsables gestor={CERRADOS.includes(t.estado) ? t.gestor : undefined} director={t.director} />}
          historial={<HistorialConCaso folio={folio} eventos={t.eventos} conRevisiones={puedeVerTodo} />}
          barra={
            // #685: las acciones del caso van arriba, justo debajo del estado. Ya no se quedan fijas al bajar: el panel
            // flotaba encima del expediente y del historial y tapaba lo que se estaba leyendo.
            <>
              {puedeVerOrden && ['alta', 'fusion', 'subdivision', 'baja'].includes(t.tipo) && (
                t.orden ? (
                  <Button variant="outline" asChild className="self-start whitespace-normal">
                    <Link to="/personal/ordenes/$id" params={{ id: t.orden.id }} search={{ folio }}>
                      <MapPinned aria-hidden /> {textoMapa(t.orden.estado)}
                    </Link>
                  </Button>
                ) : (
                  <p className="flex min-h-12 items-center text-sd text-muted-foreground">El mapa se abre al confirmar la visita</p>
                )
              )}
              {t.tipo !== 'predial' && <AvanceCaso tramite={t} cobros={{ propuesta: cobros.data?.data.propuesta?.estado, autoriza }} />}
              <CasoTramite tramite={t} gestor={puedeRevisar} director={puedeFirmar} onCambio={() => detalle.refetch()} />
              {porCorregir && <EnviarObservaciones folio={folio} corregir={porCorregir} onEnviado={actualizar} onConflicto={recargar} />}
            </>
          }
          captura={capturaCedula ? { titulo: 'Captura de la cédula', contenido: <CapturaCedula key={`captura-${t.estado}`} folio={folio} edita={edita} onEnviada={actualizar} />, primero: t.estado !== 'en_revision' || expedienteAprobado(t.requisitos) } : undefined}
          accionesDocumento={(r) => {
            const enRevision = puedeRevisar && t.estado === 'en_revision' && r.documento?.estado === 'en_revision_manual'
            // #766: lo aprobado por error se rechaza con su motivo mientras el trámite siga en revisión.
            const aprobado = puedeRevisar && t.estado === 'en_revision' && ['aprobado_manual', 'aprobado_automatico'].includes(r.documento?.estado ?? '')
            // #859: lo rechazado por error vuelve a revisión, si el solicitante no ha subido otro archivo (r.documento es el último).
            const rechazado = puedeRevisar && t.estado === 'en_revision' && r.documento?.estado === 'rechazado'
            return (
              <>
                {exento && r.clave === 'DOCUMENTO_EXENTO' && t.estado === 'recibido' ? (
                  <SubirDocumento folio={folio} clave={r.clave} nombre={r.nombre} onSubido={actualizar} />
                ) : (enRevision || aprobado) && r.documento ? (
                  <RevisarDocumento folio={folio} id={r.documento.id} nombre={r.nombre} clave={r.clave} aprobado={aprobado} tramite={t} onRevisado={actualizar} onConflicto={recargar} />
                ) : rechazado && r.documento ? (
                  <DeshacerRechazo folio={folio} id={r.documento.id} nombre={r.nombre} onDeshecho={actualizar} onConflicto={recargar} />
                ) : null}
                {puedeVerTodo && r.clave === 'INE' && r.documento && <ConsultaIne folio={folio} documento={r.documento} consulta={enRevision} />}
              </>
            )
          }}
          trabajo={(
            <>
              {exento && deOficio && <CancelarTramite tramite={t} onCancelado={actualizar} />}
              {sesion?.rol === 'GES' && permisos.includes('pago:referencia:todos') && t.sin_cuenta && (t.mio || !t.asignado) && (
                <OrdenVentanilla folio={folio}
                  pagable={t.estado === 'por_pagar' || (t.tipo === 'alta' && t.estado === 'por_autorizar')}
                  onCambio={() => detalle.refetch()} />
              )}
              {reasigna && !['emitido', 'rechazado', 'vencido', 'cancelado'].includes(t.estado) && (
                <>
                  <DecidirSoltarCaso folio={folio} onCambio={() => detalle.refetch()} />
                  <ReasignarCaso folio={folio} asignado={t.asignado} onCambio={() => detalle.refetch()} />
                </>
              )}
              {(edita || puedeFirmar) && t.tipo === 'alta' && ['pagado', 'por_autorizar', 'emitido'].includes(t.estado) && (
                <CapturaCedula key={`captura-${t.estado}`} folio={folio} edita={edita} deOficio={deOficio} onEnviada={actualizar} />
              )}
              {(propone || autoriza) && !deOficio && ['alta', 'fusion', 'subdivision'].includes(t.tipo) && (
                <CobrosMovimiento key={`cobros-${t.estado}`} folio={folio} propone={propone} autoriza={autoriza} onCambio={() => detalle.refetch()} />
              )}
              {puedeFirmar && t.estado === 'por_autorizar' && ['cedula', 'no_adeudo'].includes(t.tipo) && <FirmaDirector tramite={t} sinLlave={sesion?.tiene_llave_firma === false} onCambio={actualizar} onConflicto={recargar} />}
              <DatosCaso folio={folio} />
            </>
          )}
        />
      ) : (
        <Skeleton className="h-96 w-full" />
      )}
    </div>
  )
}
