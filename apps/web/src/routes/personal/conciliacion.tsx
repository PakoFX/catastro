import { useQuery } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { AlertTriangle, CalendarClock, Hourglass, RefreshCw } from 'lucide-react'
import { toast } from 'sonner'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Indicador } from '@/components/datos/Indicador'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { CancelarRecibo } from '@/components/pagos/CancelarRecibo'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError, textoError } from '@/lib/api/cliente'
import { getReporteConciliacionQueryOptions, useConciliarAhora, useProponerResolucion, useResolverDiscrepancia } from '@/lib/api/endpoints/pagos/pagos'
import { formatoFecha, formatoPesos } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'

const METODOS: Record<string, string> = { card: 'Tarjeta', bank_account: 'SPEI', store: 'Tienda' }

export const Route = createFileRoute('/personal/conciliacion')({
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['pago:conciliar:todos']),
  head: () => ({ meta: [{ title: 'Conciliación de pagos · Backoffice Catastro' }] }),
  component: Conciliacion,
})

/** RF-PAG-07: el Gestor propone cómo resolver un cobro que no cuadra o cancelar un recibo; el Director decide. */
function Conciliacion() {
  const reporte = useQuery(getReporteConciliacionQueryOptions())
  const conciliar = useConciliarAhora()
  const proponer = useProponerResolucion()
  const resolver = useResolverDiscrepancia()
  const r = reporte.data?.data
  const { sesion: { permisos } } = Route.useRouteContext()
  const decide = permisos.includes('pago:resolver:todos')
  const propone = permisos.includes('pago:proponer:todos')
  const tieneAcciones = decide || propone
  const columnas = tieneAcciones ? 5 : 4
  const puedeCancelar = permisos.includes('recibo:cancelar:todos')
  const puedePedir = permisos.includes('recibo:pedir_cancelacion:todos')

  async function correr() {
    try {
      const c = (await conciliar.mutateAsync()).data
      const cargos = c.cargos_por_consultar === 1 ? '1 cargo por re-consultar' : `${c.cargos_por_consultar} cargos por re-consultar`
      const ordenes = c.ordenes_expiradas === 1 ? '1 orden vencida expirada' : `${c.ordenes_expiradas} órdenes vencidas expiradas`
      toast.success(`${cargos} en Openpay; ${ordenes}`)
      // El worker re-consulta en segundos: se refresca un poco después.
      setTimeout(() => reporte.refetch(), 4000)
    } catch (e) {
      toast.error(textoError(e))
    }
  }

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina
        titulo="Conciliación de pagos"
        descripcion="Cada día a las 03:00 se vuelven a consultar en Openpay los cargos sin confirmar y se expiran las órdenes vencidas. Aquí aparecen los cobros que no cuadran."
      >
        <Button onClick={correr} disabled={conciliar.isPending}>
          <RefreshCw aria-hidden /> {conciliar.isPending ? 'Conciliando…' : 'Conciliar ahora'}
        </Button>
      </EncabezadoPagina>

      <div className="grid gap-4 sm:grid-cols-3">
        <Indicador titulo="Por resolver" icono={AlertTriangle} valor={r?.discrepancias.length} />
        <Indicador titulo="Cargos esperando a Openpay" icono={Hourglass} valor={r?.cargos_abiertos} detalle="SPEI y tienda sin pagar, 3D Secure a medias" />
        <Indicador titulo="Siguiente corrida" icono={CalendarClock} valor={r ? (r.siguiente ? formatoFecha(r.siguiente) : '—') : undefined} />
      </div>

      {!!r?.intentos_en_revision?.length && (
        <section aria-labelledby="intentos-en-revision" className="space-y-2">
          <h2 id="intentos-en-revision" className="text-sh1">Intentos de pago en revisión</h2>
          <p>Consulta cada identificador de orden en Openpay. El trámite queda bloqueado mientras el resultado siga sin confirmarse.</p>
          <ul className="space-y-2">
            {r.intentos_en_revision.map((i) => (
              <li key={i.order_id} className="flex flex-wrap gap-x-3">
                <span>{i.folio}</span>
                <span>{METODOS[i.metodo] ?? i.metodo}</span>
                <span className="font-mono">{i.order_id}</span>
              </li>
            ))}
          </ul>
        </section>
      )}

      <MarcoTabla>
        {/* #695: cinco columnas para que a 1280 px, con el menú del personal, quepan el motivo y los botones del Director. */}
        <Table movil="filas" aria-label="Cobros por conciliar">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Trámite y cargo</TableHead>
              <TableHead className="text-right">Cobrado</TableHead>
              <TableHead>Pagado</TableHead>
              <TableHead>Motivo</TableHead>
              {tieneAcciones && <TableHead>
                <span className="sr-only">Acciones</span>
              </TableHead>}
            </TableRow>
          </TableHeader>
          <TableBody>
            {reporte.isPending ? (
              <FilasCargando columnas={columnas} />
            ) : reporte.isError ? (
              <FilaMensaje columnas={columnas} error>{interpretarError(reporte.error).message}</FilaMensaje>
            ) : r?.discrepancias.length === 0 ? (
              <FilaMensaje columnas={columnas}>Todo cuadra: no hay cobros por resolver.</FilaMensaje>
            ) : (
              r?.discrepancias.map((d) => (
                <TableRow key={d.pago_id}>
                  <TableCell etiquetaMovil="Trámite y cargo">
                    <span className="block font-mono">{d.folio}</span>
                    <span className="block font-mono text-sd text-muted-foreground">{d.openpay_id}</span>
                    <span className="block text-sd text-muted-foreground">{METODOS[d.metodo] ?? d.metodo}</span>
                  </TableCell>
                  <TableCell etiquetaMovil="Cobrado" className="tabular-nums sm:text-right">
                    <span className="block">{formatoPesos(d.monto)}</span>
                    <span className="block text-sd text-muted-foreground">Orden: {formatoPesos(d.monto_orden)}</span>
                  </TableCell>
                  <TableCell etiquetaMovil="Pagado">{d.completado_en ? formatoFecha(d.completado_en) : '—'}</TableCell>
                  <TableCell etiquetaMovil="Motivo" className="min-w-56 whitespace-normal">
                    {d.motivo}
                    {d.propuesta && <span className="block text-sd text-muted-foreground">Propuesta: {d.propuesta}</span>}
                    {decide && !d.propuesta && <span className="block text-sd text-muted-foreground">En espera de la propuesta del Gestor.</span>}
                  </TableCell>
                  {tieneAcciones && <TableCell etiquetaMovil="Acciones">
                    {decide ? (
                      <div className="flex flex-wrap gap-2">
                        {([true, false] as const).map((acepta) => {
                          const confirmaDevolucion = acepta && d.requiere_confirmar_devolucion
                          const confirmar = confirmaDevolucion ? 'Confirmar devolución realizada' : acepta ? 'Aceptar' : 'Devolver'
                          const titulo = confirmaDevolucion ? 'Confirmar devolución realizada' : acepta ? 'Aceptar la propuesta' : 'Devolver al Gestor'
                          return (
                            <DialogoMotivo
                              key={String(acepta)}
                              disparador={
                                <Button variant="outline" disabled={!d.propuesta}>
                                  {confirmar}
                                </Button>
                              }
                              titulo={`${titulo} · ${d.folio}`}
                              descripcion={confirmaDevolucion
                                ? `Confirma que ya se devolvieron ${formatoPesos(d.monto)} (${METODOS[d.metodo] ?? d.metodo}). Se registrará la devolución y se cancelará el recibo asociado. Propuesta: ${d.propuesta}`
                                : d.propuesta ?? ''}
                              confirmar={confirmar}
                              variante="default"
                              minimo={5}
                              campo="nota"
                              accion={async (nota) => {
                                await resolver.mutateAsync({ pagoId: d.pago_id, data: { acepta, nota, confirma_devolucion: confirmaDevolucion } })
                                toast.success(acepta ? 'Discrepancia resuelta' : 'Propuesta devuelta')
                                await reporte.refetch()
                              }}
                            />
                          )
                        })}
                      </div>
                    ) : propone && (
                      <DialogoMotivo
                        disparador={<Button variant="outline">Proponer solución</Button>}
                        titulo={`Proponer solución para ${d.folio}`}
                        descripcion={d.requiere_confirmar_devolucion
                          ? 'Registra cómo se realizó la devolución. El Director confirma que el dinero ya fue devuelto.'
                          : 'Anota qué se debe hacer (por ejemplo, devolver en el panel de Openpay). El Director decide y queda en la bitácora.'}
                        confirmar="Enviar al Director"
                        variante="default"
                        minimo={5}
                        accion={async (nota) => {
                          await proponer.mutateAsync({ pagoId: d.pago_id, data: { nota } })
                          toast.success('Propuesta enviada')
                          await reporte.refetch()
                        }}
                      />
                    )}
                  </TableCell>}
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </MarcoTabla>

      {/* Va al final: aparecer al cargar la sesión no empuja nada de arriba. */}
      {(puedeCancelar || puedePedir) && <CancelarRecibo decide={puedeCancelar} pendientes={r?.cancelaciones ?? []} />}
    </AnchoPagina>
  )
}
