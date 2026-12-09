import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { PanelPago } from '@/components/pagos/PanelPago'
import { seCobra } from '@/components/pagos/seCobra'
import { AceptarConstancia } from '@/components/tramites/AceptarConstancia'
import { DatosCaso } from '@/components/tramites/CasoTramite'
import { EnviarARevision } from '@/components/tramites/EnviarARevision'
import { FichaTramite } from '@/components/tramites/FichaTramite'
import { SubirDocumento } from '@/components/tramites/SubirDocumento'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { getCasoTramiteQueryOptions, getDetalleQueryKey, getDetalleQueryOptions, getMisTramitesQueryKey, useCancelar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { exigirSesion } from '@/lib/sesion-guardia'
import { expedienteCompleto } from '@/lib/tramites'

export const Route = createFileRoute('/_publico/mis-tramites/$folio')({
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios', 'tramite:solicitar:instrumento']),
  head: ({ params }) => ({ meta: [{ title: `${params.folio} · Catastro Coatzacoalcos` }] }),
  component: MiTramite,
})

function MiTramite() {
  const { folio } = Route.useParams()
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleQueryOptions(folio))
  // Si el tipo de trámite tiene tarifa vigente se muestra el recuadro de pago (alta y otros no se cobran).
  const tarifas = useQuery(getTarifasVigentesQueryOptions())
  const caso = useQuery(getCasoTramiteQueryOptions(folio)).data?.data
  const cancelar = useCancelar()
  const t = detalle.data?.data

  // La respuesta trae el detalle ya actualizado: se pone en caché y se refresca la lista.
  async function actualizar(nuevo: DetalleTramiteOutput) {
    queryClient.setQueryData(getDetalleQueryKey(folio), { ...detalle.data, data: nuevo })
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getMisTramitesQueryKey()[0]) })
  }

  async function alCancelar() {
    const r = await cancelar.mutateAsync({ folio })
    await actualizar(r.data)
    toast.success(`Trámite ${folio} cancelado`)
  }

  const completo = !!t && expedienteCompleto(t.requisitos)
  const porAceptar = t?.tipo === 'no_adeudo' && caso?.falta_aceptar !== false
  const recibeDocumentos = t?.estado === 'recibido' || t?.estado === 'observaciones'
  // Si las tarifas no cargan, se muestra el recuadro como antes: no se le esconde el pago a quien sí debe pagar.
  const cobrable = (tipo: string) => tarifas.isError || seCobra(tipo, tarifas.data?.data.elementos ?? [])

  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
      <Link to="/mis-tramites" search={{ pagina: 1 }} className="flex items-center gap-1 text-sd font-semibold text-primary">
        <ArrowLeft className="size-4" aria-hidden /> Mis trámites
      </Link>
      {/* Se espera también a las tarifas: el recuadro de pago no aparece después y empuja lo de abajo. */}
      {detalle.isError ? (
        <ErrorConsulta consulta={detalle} />
      ) : !t || tarifas.isPending ? (
        <Skeleton className="h-96 w-full" />
      ) : (
        <FichaTramite
          tramite={t}
          ayuda={t.estado === 'recibido' && completo && !porAceptar ? 'Ya puedes enviarlo a revisión cuando quieras.' : undefined}
          accionesDocumento={(r) => {
            const estado = r.documento?.estado
            if (!recibeDocumentos || (estado && estado !== 'rechazado' && estado !== 'vencido')) return null
            return <SubirDocumento folio={folio} clave={r.clave} nombre={r.nombre} reemplazo={!!estado} onSubido={actualizar} />
          }}
        >
          {cobrable(t.tipo) && ['por_pagar', 'pagado', 'por_autorizar', 'emitido'].includes(t.estado) && (
            <PanelPago folio={folio} puedePagar={t.estado === 'por_pagar' || (t.tipo === 'alta' && t.estado === 'por_autorizar')} />
          )}
          <DatosCaso folio={folio} />
          {t.estado === 'recibido' && <EnviarARevision folio={folio} completo={completo} porAceptar={porAceptar} onEnviado={actualizar} />}
          {t.tipo === 'no_adeudo' && t.estado === 'recibido' && <AceptarConstancia folio={folio} onAceptada={actualizar} />}
          {t.estado === 'recibido' && (
            <DialogoMotivo
              disparador={<Button variant="outline">Cancelar trámite</Button>}
              titulo={`Cancelar ${t.folio}`}
              descripcion="El trámite se cierra y no se puede reabrir; puedes iniciar otro después."
              confirmar="Cancelar trámite"
              accion={alCancelar}
            />
          )}
        </FichaTramite>
      )}
    </div>
  )
}
