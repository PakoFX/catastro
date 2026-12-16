import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { useQuery } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import { EsqueletoPago, PaginaPago } from '@/components/pagos/PaginaPago'
import { PasosTramite } from '@/components/tramites/PasosTramite'
import { getDetalleQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { PERMISOS_MIS_TRAMITES } from '@/lib/roles'
import { exigirPermiso, exigirSesion } from '@/lib/sesion-guardia'
import { estadoTramite, TIPOS_TRAMITE } from '@/lib/tramites'
import { cn } from '@/lib/utils'

const TERMINADOS = ['cancelado', 'rechazado', 'vencido']
// El primer y el último círculo de los pasos van al 12.5 % de cada orilla (BarraPasos): el pago y el título, igual.
const MARGEN = 'lg:mx-[12.5%]'

export const Route = createFileRoute('/_publico/mis-tramites/$folio_/pago')({
  beforeLoad: async ({ context, location }) => {
    const { sesion } = await exigirSesion(context.queryClient, location.href, PERMISOS_MIS_TRAMITES)
    exigirPermiso(sesion, ['pago:pagar:propios'])
  },
  // `?id=` con el que Openpay regresa del 3D Secure: se verifica una vez al llegar.
  validateSearch: z.object({ id: z.string().regex(/^[a-z0-9]{1,40}$/).optional().catch(undefined) }),
  head: ({ params }) => ({ meta: [{ title: `Pago ${params.folio} · Catastro Coatzacoalcos` }] }),
  // RF-CTA-16: sin validar la identidad, la cuenta ciudadana ve «Antes valida tu identidad».
  component: () => (
    <RequiereIdentidad>
      <Pago />
    </RequiereIdentidad>
  ),
})

function Pago() {
  const { folio } = Route.useParams()
  const { id } = Route.useSearch()
  const detalle = useQuery(getDetalleQueryOptions(folio))
  const t = detalle.data?.data
  const pasoPorPago = t?.eventos.some((evento) => evento.a === 'pagado') ?? false
  const mostrarPago = t && (['por_pagar', 'pagado', 'emitido'].includes(t.estado) ||
    t.estado === 'por_autorizar' && (t.tipo !== 'alta' || pasoPorPago) ||
    t.estado === 'en_controversia' && t.tipo === 'cambio_propietario')

  return (
    <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-6 px-4 py-8 sm:px-6">
      {/* El regreso y el título van al mismo margen que el pago (del primer paso al último). */}
      <div className={cn('flex flex-col items-start gap-6', MARGEN)}>
      {t?.tipo === 'predial'
        ? <EnlaceRegreso to="/recibos">Pagos del predial</EnlaceRegreso>
        : <EnlaceRegreso to="/mis-tramites/$folio" params={{ folio }}>Expediente</EnlaceRegreso>}
      <div>
        <h1 className="font-serif text-h1">Pago de tu trámite</h1>
        {/* Renglón reservado: el tipo llega con el detalle sin mover lo de abajo. */}
        <p className="min-h-6 text-muted-foreground">{t && `${TIPOS_TRAMITE[t.tipo] ?? t.tipo} · ${folio}`}</p>
      </div>
      </div>
      {/* #650: si el trámite no carga (no existe, no es tuyo o falló), el aviso va en lugar de los pasos y del pago;
          antes los pasos se quedaban en esqueleto para siempre. */}
      {detalle.isError ? (
        <ErrorConsulta consulta={detalle} />
      ) : (
        <>
          <PasosTramite tipo={t?.tipo} estado={t?.estado} pagado={pasoPorPago} />
          {/* El pago ocupa lo mismo que la línea de los pasos: del primer círculo al último (al 12.5 % de
              cada orilla). En teléfono, todo el ancho. */}
          <div className={MARGEN}>
          {!t ? (
            <EsqueletoPago />
          ) : mostrarPago ? (
            <PaginaPago tramite={t} cargoRetorno={id} onPagado={() => detalle.refetch()} />
          ) : (
            <p role="status" className="rounded-md bg-muted p-4">
              {/* #762: un trámite que ya terminó (cancelado, rechazado o vencido) no espera revisión: ya no se paga. */}
              {TERMINADOS.includes(t.estado)
                ? `Este trámite está «${estadoTramite(t.estado).etiqueta.toLowerCase()}»: ya no hay nada que pagar.`
                : 'Este trámite todavía no está listo para pagarse: primero se revisan tus documentos.'}
            </p>
          )}
          </div>
        </>
      )}
    </div>
  )
}
