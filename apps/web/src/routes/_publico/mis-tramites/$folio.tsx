import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'

import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { PanelPago } from '@/components/pagos/PanelPago'
import { HistorialPago } from '@/components/pagos/HistorialPago'
import { seCobra } from '@/components/pagos/seCobra'
import { RecibosDelTramite } from '@/components/recibos/RecibosDelTramite'
import { AceptarConstancia } from '@/components/tramites/AceptarConstancia'
import { CancelarTramite } from '@/components/tramites/CancelarTramite'
import { DatosCaso } from '@/components/tramites/CasoTramite'
import { EnviarARevision } from '@/components/tramites/EnviarARevision'
import { FichaTramite } from '@/components/tramites/FichaTramite'
import { QuitarDocumento } from '@/components/tramites/QuitarDocumento'
import { SubirDocumento } from '@/components/tramites/SubirDocumento'
import { SubirIne } from '@/components/tramites/SubirIne'
import { Skeleton } from '@/components/ui/skeleton'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { getRecibosTramiteQueryOptions } from '@/lib/api/endpoints/pagos/pagos'
import { getCasoTramiteQueryOptions, getDetalleQueryKey, getDetalleQueryOptions, getMisTramitesQueryKey } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { PERMISOS_MIS_TRAMITES, tieneAlgunPermiso } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'
import { expedienteCompleto } from '@/lib/tramites'

export const Route = createFileRoute('/_publico/mis-tramites/$folio')({
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, PERMISOS_MIS_TRAMITES),
  head: ({ params }) => ({ meta: [{ title: `${params.folio} · Catastro Coatzacoalcos` }] }),
  // RF-CTA-16: sin validar la identidad, la cuenta ciudadana ve «Antes valida tu identidad».
  component: () => (
    <RequiereIdentidad>
      <MiTramite />
    </RequiereIdentidad>
  ),
})

function MiTramite() {
  const { folio } = Route.useParams()
  const { sesion } = Route.useRouteContext()
  const queryClient = useQueryClient()
  const puedeSubir = sesion.permisos.includes('documento:subir:propios')
  const puedePagar = sesion.permisos.includes('pago:pagar:propios')
  const vePagos = tieneAlgunPermiso(sesion, ['pago:pagar:propios', 'tramite:ver:todos', 'pago:conciliar:todos'])
  const detalle = useQuery({
    ...getDetalleQueryOptions(folio),
    // DIO-12: con hora límite para cancelar se vuelve a consultar, por si vence o un Gestor toma el caso.
    refetchInterval: (q) => (q.state.data?.data.cancelacion?.hasta ? 30_000 : false),
  })
  // Si el tipo de trámite tiene tarifa vigente se muestra el recuadro de pago (alta y otros no se cobran).
  const caso = useQuery(getCasoTramiteQueryOptions(folio)).data?.data
  const t = detalle.data?.data
  const consultaTarifas = vePagos && t?.estado !== 'rechazado'
  const tarifas = useQuery({ ...getTarifasVigentesQueryOptions(), enabled: consultaTarifas })
  const recibos = useQuery(getRecibosTramiteQueryOptions(folio, {
    query: {
      enabled: vePagos && !!t,
      select: ({ data }) => {
        if (!Array.isArray(data)) throw new Error('Respuesta de recibos inválida')
        return data
      },
    },
  }))

  // La respuesta trae el detalle ya actualizado: se pone en caché y se refresca la lista.
  async function actualizar(nuevo: DetalleTramiteOutput) {
    queryClient.setQueryData(getDetalleQueryKey(folio), { ...detalle.data, data: nuevo })
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getMisTramitesQueryKey()[0]) })
  }

  const corrige = t?.estado === 'observaciones'
  // #993: al corregir, lo vencido se reemplaza aunque sea opcional (la API lo exige igual).
  const completo = !!t && expedienteCompleto(t.requisitos) && !(corrige && t.requisitos.some((r) => r.documento?.estado === 'vencido'))
  const porAceptar = t?.tipo === 'no_adeudo' && caso?.falta_aceptar !== false
  const recibeDocumentos = t?.estado === 'recibido' || corrige
  // Si las tarifas no cargan, se muestra el recuadro como antes: no se le esconde el pago a quien sí debe pagar.
  const cobrable = (tipo: string) => tarifas.isError || seCobra(tipo, tarifas.data?.data.elementos ?? [])

  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
      <EnlaceRegreso to="/mis-tramites" search={{ pagina: 1 }}>Mis trámites</EnlaceRegreso>
      {/* Se espera también a las tarifas: el recuadro de pago no aparece después y empuja lo de abajo. */}
      {detalle.isError ? (
        <ErrorConsulta consulta={detalle} />
      ) : !t || (consultaTarifas && tarifas.isPending) ? (
        <Skeleton className="h-96 w-full" />
      ) : (
        <FichaTramite
          tramite={t}
          envioExpediente={puedeSubir && recibeDocumentos && (
            <EnviarARevision
              folio={folio}
              completo={completo}
              porAceptar={porAceptar}
              corrige={corrige}
              faltanOpcionales={t.requisitos.some((r) => !r.obligatorio && !r.documento)}
              onEnviado={actualizar}
            />
          )}
          ayuda={puedeSubir && recibeDocumentos && completo && !porAceptar ? `${corrige ? 'Ya están tus correcciones, pero falta enviarlas' : 'Ya está completo, pero falta enviarlo'}: pulsa «Enviar a revisión».` : t.estado === 'pagado' && ['alta', 'fusion', 'subdivision'].includes(t.tipo) ? 'Pago confirmado; sigue el trazo del predio y la autorización de Dirección.' : undefined}
          accionesDocumento={(r) => {
            const estado = r.documento?.estado
            // #635: antes de enviarlo, lo que espera en «pendiente» se cambia o se quita.
            const sinEnviar = recibeDocumentos && estado === 'pendiente'
            if (!puedeSubir || !recibeDocumentos || (estado && !sinEnviar && estado !== 'rechazado' && estado !== 'vencido')) return null
            const Subir = r.clave === 'INE' ? SubirIne : SubirDocumento
            return (
              <>
                <Subir folio={folio} clave={r.clave} nombre={r.nombre} reemplazo={!!estado}
                  etiqueta={sinEnviar ? 'Cambiar archivo' : estado === 'rechazado' ? 'Subir versión corregida' : estado === 'vencido' ? 'Subir documento vigente' : undefined}
                  onSubido={actualizar} />
                {sinEnviar && r.documento && <QuitarDocumento folio={folio} id={r.documento.id} nombre={r.nombre} onQuitado={actualizar} />}
              </>
            )
          }}
        >
          {vePagos && t.estado === 'rechazado' && <HistorialPago folio={folio} />}
          {vePagos && ['por_pagar', 'pagado', 'por_autorizar', 'emitido'].includes(t.estado) && cobrable(t.tipo) && (
            <PanelPago
              folio={folio}
              tipoTramite={t.tipo}
              puedePagar={puedePagar && (t.estado === 'por_pagar' || (t.tipo === 'alta' && t.estado === 'por_autorizar'))}
              foliosListados={recibos.isSuccess ? recibos.data.map((r) => r.folio) : undefined}
            />
          )}
          {vePagos && <RecibosDelTramite folio={folio} consulta={recibos} />}
          <DatosCaso folio={folio} />
          {t.tipo === 'no_adeudo' && t.estado === 'recibido' && <AceptarConstancia folio={folio} onAceptada={actualizar} />}
          <CancelarTramite tramite={t} onCancelado={actualizar} />
        </FichaTramite>
      )}
    </div>
  )
}
