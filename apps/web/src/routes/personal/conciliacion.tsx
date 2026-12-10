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
import { interpretarError } from '@/lib/api/cliente'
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
  const columnas = tieneAcciones ? 8 : 7
  const puedeCancelar = permisos.includes('recibo:cancelar:todos')
  const puedePedir = permisos.includes('recibo:pedir_cancelacion:todos')

  async function correr() {
    try {
      const c = (await conciliar.mutateAsync()).data
      toast.success(`${c.cargos_por_consultar} cargos por re-consultar en Openpay; ${c.ordenes_expiradas} órdenes vencidas expiradas`)
      // El worker re-consulta en segundos: se refresca un poco después.
      setTimeout(() => reporte.refetch(), 4000)
    } catch (e) {
      toast.error(interpretarError(e).message)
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

      <MarcoTabla>
        <Table aria-label="Cobros por conciliar">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Trámite</TableHead>
              <TableHead>Cargo en Openpay</TableHead>
              <TableHead>Método</TableHead>
              <TableHead className="text-right">Cobrado</TableHead>
              <TableHead className="text-right">Orden</TableHead>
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
                  <TableCell className="font-mono">{d.folio}</TableCell>
                  <TableCell className="font-mono">{d.openpay_id}</TableCell>
                  <TableCell>{METODOS[d.metodo] ?? d.metodo}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatoPesos(d.monto)}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatoPesos(d.monto_orden)}</TableCell>
                  <TableCell>{d.completado_en ? formatoFecha(d.completado_en) : '—'}</TableCell>
                  <TableCell className="max-w-72">
                    {d.motivo}
                    {d.propuesta && <span className="block text-sd text-muted-foreground">Propuesta: {d.propuesta}</span>}
                    {decide && !d.propuesta && <span className="block text-sd text-muted-foreground">En espera de la propuesta del Gestor.</span>}
                  </TableCell>
                  {tieneAcciones && <TableCell>
                    {decide ? (
                      <div className="flex gap-2">
                        {([true, false] as const).map((acepta) => (
                          <DialogoMotivo
                            key={String(acepta)}
                            disparador={
                              <Button variant="outline" disabled={!d.propuesta}>
                                {acepta ? 'Aceptar' : 'Devolver'}
                              </Button>
                            }
                            titulo={`${acepta ? 'Aceptar la propuesta' : 'Devolver al Gestor'} · ${d.folio}`}
                            descripcion={d.propuesta ?? ''}
                            confirmar={acepta ? 'Aceptar' : 'Devolver'}
                            variante="default"
                            minimo={5}
                            accion={async (nota) => {
                              await resolver.mutateAsync({ pagoId: d.pago_id, data: { acepta, nota } })
                              toast.success(acepta ? 'Discrepancia resuelta' : 'Propuesta devuelta')
                              await reporte.refetch()
                            }}
                          />
                        ))}
                      </div>
                    ) : propone && (
                      <DialogoMotivo
                        disparador={<Button variant="outline">Proponer solución</Button>}
                        titulo={`Proponer solución para ${d.folio}`}
                        descripcion="Anota qué se debe hacer (por ejemplo, devolver en el panel de Openpay). El Director decide y queda en la bitácora."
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
