import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { TriangleAlert } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { SugerenciaCobrosAlta } from '@/components/tramites/SugerenciaCobrosAlta'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { getCobrosTramiteQueryKey, getCobrosTramiteQueryOptions, useDecidirCobros, useProponerCobros } from '@/lib/api/endpoints/pagos/pagos'
import type { CobrosTramiteOutput } from '@/lib/api/modelos'
import { SolicitudCobros, solicitudCobrosRenglonesItemCantidadMax } from '@/lib/api/modelos/solicitudCobros.zod'
import { errorCantidad } from '@/lib/cobros'
import { formatoPesos } from '@/lib/formato'
import { MOTIVOS_DEVOLVER_COBROS, MOTIVOS_RECHAZO_TRAMITE } from '@/lib/motivos-sugeridos'

// El total de la pantalla es una estimación. La API vuelve a calcular y valida la propuesta.
const UMBRAL_CONFIRMACION = 1_000_000n
const montoEnCentavos = z.string().regex(/^\d+(?:\.\d{1,2})?$/).transform((monto) => {
  const [pesos, centavos = ''] = monto.split('.')
  return BigInt(pesos + centavos.padEnd(2, '0'))
})

function pesosDeCentavos(centavos: bigint) {
  return formatoPesos(`${centavos / 100n}.${String(centavos % 100n).padStart(2, '0')}`)
}

const ESTADOS: Record<string, string> = {
  por_autorizar: 'En espera del Director',
  pendiente: 'Autorizados; falta el pago',
  pagada: 'Pagados',
  expirada: 'La orden venció sin pago',
  cancelada: 'No autorizados',
}

const DECISIONES = [
  { decision: 'autoriza', boton: 'Autorizar', titulo: 'Autorizar los cobros', descripcion: 'Se avisa al solicitante para que pague. Nadie traza hasta que pague.', variante: 'default' },
  { decision: 'devuelve', boton: 'Devolver', titulo: 'Devolver al Gestor', descripcion: 'El Gestor corrige y vuelve a proponer.', variante: 'outline' },
  { decision: 'rechaza', boton: 'Rechazar trámite', titulo: 'Rechazar el trámite', descripcion: 'El trámite termina y el solicitante ve el motivo.', variante: 'destructive' },
] as const

/** RF-COB-01: el Gestor propone los cobros de un movimiento y el Director los autoriza, devuelve o rechaza. */
export function CobrosMovimiento({ folio, propone, autoriza, onCambio }: { folio: string; propone: boolean; autoriza: boolean; onCambio: () => Promise<unknown> }) {
  const queryClient = useQueryClient()
  const consulta = useQuery(getCobrosTramiteQueryOptions(folio))
  const proponer = useProponerCobros()
  const decidir = useDecidirCobros()
  const [cantidades, setCantidades] = useState<Record<number, number | undefined>>({})
  const [confirmando, setConfirmando] = useState(false)
  const [error, setError] = useState('')
  const c = consulta.data?.data

  async function guardar(data: CobrosTramiteOutput, mensaje: string) {
    queryClient.setQueryData(getCobrosTramiteQueryKey(folio), { ...consulta.data, data })
    toast.success(mensaje)
    await onCambio()
  }

  async function enviar(data: z.infer<typeof SolicitudCobros>) {
    try {
      setError('')
      const r = await proponer.mutateAsync({ folio, data })
      setConfirmando(false)
      await guardar(r.data, 'Cobros enviados al Director')
    } catch (e) {
      const problema = interpretarError(e)
      setError(problema.campos.renglones ?? problema.detalle ?? problema.message)
      setConfirmando(false)
    }
  }

  if (consulta.isError)
    return (
      <Panel titulo="Cobros">
        <p role="alert" className="text-destructive">
          {interpretarError(consulta.error).message}
        </p>
      </Panel>
    )
  if (!c) return <Skeleton className="h-40 w-full" />
  const p = c.propuesta
  const sugerencia = c.sugerencia
  const renglones = c.tarifas.flatMap(({ tarifa_id }) => {
    const cantidad = cantidades[tarifa_id]
    return cantidad ? [{ tarifa_id, cantidad }] : []
  })
  const solicitud = SolicitudCobros.safeParse({ renglones })
  const subtotales = c.tarifas.map((tarifa) => {
    const cantidad = cantidades[tarifa.tarifa_id] ?? 0
    const monto = montoEnCentavos.safeParse(tarifa.monto)
    return cantidad === 0 ? 0n : monto.success && Number.isSafeInteger(cantidad) && cantidad > 0 ? monto.data * BigInt(cantidad) : null
  })
  const total = subtotales.reduce<bigint | null>((suma, subtotal) =>
    suma === null || subtotal === null ? null : suma + subtotal, 0n)
  const totalVisible = total === null ? 'No disponible' : pesosDeCentavos(total)
  const errores = c.tarifas.map((t) => errorCantidad(cantidades[t.tarifa_id], solicitudCobrosRenglonesItemCantidadMax))
  const permiteEnviar = solicitud.success && renglones.length > 0 && total !== null && !proponer.isPending
  // #1042: el botón desactivado dice por qué.
  const motivoBloqueo = errores.some(Boolean) ? 'Corrige las cantidades marcadas.'
    : renglones.length === 0 ? 'Escribe la cantidad de al menos un concepto.' : undefined
  const devuelto = propone && c.listo && p?.estado === 'cancelada' ? p.observaciones : undefined
  return (
    <Panel titulo="Cobros">
      {devuelto && (
        <p className="rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
          <strong>Motivo de la devolución:</strong> {devuelto}
        </p>
      )}
      {p ? (
        <div className="flex flex-col gap-1">
          <p className="font-semibold">
            {ESTADOS[p.estado] ?? p.estado} · {formatoPesos(p.monto)}
          </p>
          <ul className="text-sd text-muted-foreground">
            {p.conceptos.map((x) => (
              <li key={x.descripcion}>
                {x.descripcion}: {formatoPesos(x.monto)}
              </li>
            ))}
          </ul>
          {p.observaciones && !devuelto && <p className="text-sd">Motivo: {p.observaciones}</p>}
        </div>
      ) : null}
      {c.avisos.length > 0 && (
        // #490: el detector solo sugiere; Autorizar sigue disponible.
        <section aria-labelledby={`avisos-${folio}`} className="flex flex-col gap-2 rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
          <h3 id={`avisos-${folio}`} className="flex items-center gap-2 font-semibold">
            <TriangleAlert aria-hidden className="size-4 shrink-0" />
            Revisa antes de decidir
          </h3>
          <ul className="flex list-disc flex-col gap-1 pl-5">
            {c.avisos.map((a) => (
              <li key={a.clave}>{a.mensaje}</li>
            ))}
          </ul>
          <p>Es solo una sugerencia: puedes autorizar si el cobro es correcto.</p>
        </section>
      )}
      {c.ot_id != null && (
        <Link
          to="/personal/ordenes/$id"
          params={{ id: c.ot_id }}
          className="w-fit font-semibold text-primary underline underline-offset-4 focus-visible:rounded-sm focus-visible:outline-2 focus-visible:outline-ring"
        >
          Ver el trazo en el mapa
        </Link>
      )}
      {!p && (
        !c.listo && <p className="text-sd text-muted-foreground">Se proponen cuando el expediente está completo.</p>
      )}
      {propone && c.listo && (
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault()
            if (!permiteEnviar || !solicitud.success || total === null) return
            if (total >= UMBRAL_CONFIRMACION) setConfirmando(true)
            else void enviar(solicitud.data)
          }}
        >
          {sugerencia && (
            <SugerenciaCobrosAlta
              sugerencia={sugerencia}
              tarifas={c.tarifas}
              onUsar={() => setCantidades(Object.fromEntries(sugerencia.renglones.map((r) => [r.tarifa_id, r.cantidad])))}
            />
          )}
          {c.tarifas.map((t, indice) => {
            const subtotal = subtotales[indice]
            const fallo = errores[indice]
            return (
              <div key={t.tarifa_id} className="grid min-w-0 grid-cols-[minmax(0,1fr)_6rem] items-end gap-x-3 gap-y-2 rounded-md border border-border p-3">
                <div className="min-w-0">
                  <p id={`concepto-${t.tarifa_id}`} className="text-sd font-semibold">{t.concepto}</p>
                  <p className="text-sd text-muted-foreground">{formatoPesos(t.monto)} por unidad</p>
                </div>
                <div className="grid gap-1">
                  <Label id={`cantidad-${t.tarifa_id}`} htmlFor={`cobro-${t.tarifa_id}`}>Cantidad</Label>
                  <Input
                    id={`cobro-${t.tarifa_id}`}
                    aria-labelledby={`cantidad-${t.tarifa_id} concepto-${t.tarifa_id}`}
                    aria-invalid={fallo ? true : undefined}
                    aria-describedby={fallo ? `error-cobro-${t.tarifa_id}` : undefined}
                    type="number"
                    min={0}
                    max={solicitudCobrosRenglonesItemCantidadMax}
                    step={1}
                    value={cantidades[t.tarifa_id] ?? ''}
                    onChange={(e) => {
                      const cantidad = e.target.valueAsNumber
                      setCantidades((actuales) => ({ ...actuales, [t.tarifa_id]: Number.isFinite(cantidad) ? cantidad : undefined }))
                    }}
                  />
                </div>
                {fallo && <p id={`error-cobro-${t.tarifa_id}`} className="col-span-2 text-sd text-destructive">{fallo}</p>}
                <p className="col-span-2 flex justify-between gap-2 text-sd">
                  <span>Subtotal</span>
                  <span className="font-semibold tabular-nums">{subtotal == null ? '—' : pesosDeCentavos(subtotal)}</span>
                </p>
              </div>
            )
          })}
          <p className="flex justify-between gap-2 border-t pt-3 font-semibold">
            <span>Total estimado</span>
            <output className="tabular-nums">{totalVisible}</output>
          </p>
          <p role="alert" className="min-h-5 text-sd text-destructive">
            {error}
          </p>
          {!proponer.isPending && motivoBloqueo && <p className="text-sd text-muted-foreground">{motivoBloqueo}</p>}
          <Button type="submit" disabled={!permiteEnviar}>
            Proponer cobros
          </Button>
        </form>
      )}
      <Dialog open={confirmando} onOpenChange={setConfirmando}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Confirmar total de cobros</DialogTitle>
            <DialogDescription>
              El total estimado es {totalVisible}. Revisa las cantidades antes de enviar la propuesta al Director.
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={() => setConfirmando(false)}>Volver a revisar</Button>
            <Button type="button" disabled={!permiteEnviar} onClick={() => solicitud.success && void enviar(solicitud.data)}>
              Confirmar y proponer
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
      {autoriza && p?.estado === 'por_autorizar' && (
        <div className="flex flex-wrap gap-2">
          {DECISIONES.map((d) => (
            <DialogoMotivo
              key={d.decision}
              disparador={<Button variant={d.variante}>{d.boton}</Button>}
              titulo={d.titulo}
              descripcion={d.descripcion}
              confirmar={d.boton}
              variante={d.decision === 'rechaza' ? 'destructive' : 'default'}
              {...(d.decision === 'autoriza'
                ? {
                    accion: async () => {
                      const r = await decidir.mutateAsync({ folio, data: { decision: d.decision } })
                      await guardar(r.data, 'Cobros autorizados')
                    },
                  }
                : {
                    minimo: 5,
                    cuando: d.decision === 'devuelve' ? 'Devuélvelos si solo hay que corregir los cobros. Si el trámite no tiene arreglo, usa «Rechazar trámite».' : 'Solo si no tiene arreglo. Si hay que corregir los cobros, usa «Devolver».',
                    sugerencias: d.decision === 'devuelve' ? MOTIVOS_DEVOLVER_COBROS : MOTIVOS_RECHAZO_TRAMITE,
                    accion: async (motivo: string) => {
                      const r = await decidir.mutateAsync({ folio, data: { decision: d.decision, motivo } })
                      await guardar(r.data, d.decision === 'devuelve' ? 'Cobros devueltos' : 'Trámite rechazado')
                    },
                  })}
            />
          ))}
        </div>
      )}
    </Panel>
  )
}
