import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { SugerenciaCobrosAlta } from '@/components/tramites/SugerenciaCobrosAlta'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { getCobrosTramiteQueryKey, getCobrosTramiteQueryOptions, useDecidirCobros, useProponerCobros } from '@/lib/api/endpoints/pagos/pagos'
import type { CobrosTramiteOutput } from '@/lib/api/modelos'
import { formatoPesos } from '@/lib/formato'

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
  const [cantidades, setCantidades] = useState<Record<number, number>>({})
  const [error, setError] = useState('')
  const c = consulta.data?.data

  async function guardar(data: CobrosTramiteOutput, mensaje: string) {
    queryClient.setQueryData(getCobrosTramiteQueryKey(folio), { ...consulta.data, data })
    toast.success(mensaje)
    await onCambio()
  }

  async function enviar() {
    const renglones = Object.entries(cantidades)
      .filter(([, n]) => n > 0)
      .map(([id, cantidad]) => ({ tarifa_id: Number(id), cantidad }))
    try {
      setError('')
      const r = await proponer.mutateAsync({ folio, data: { renglones } })
      await guardar(r.data, 'Cobros enviados al Director')
    } catch (e) {
      const problema = interpretarError(e)
      setError(problema.campos.renglones ?? problema.detalle ?? problema.message)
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
  return (
    <Panel titulo="Cobros">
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
          {p.observaciones && <p className="text-sd">Motivo: {p.observaciones}</p>}
        </div>
      ) : (
        !c.listo && <p className="text-sd text-muted-foreground">Se proponen cuando el expediente está completo.</p>
      )}
      {propone && c.listo && (
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault()
            void enviar()
          }}
        >
          {sugerencia && (
            <SugerenciaCobrosAlta
              sugerencia={sugerencia}
              tarifas={c.tarifas}
              onUsar={() => setCantidades(Object.fromEntries(sugerencia.renglones.map((r) => [r.tarifa_id, r.cantidad])))}
            />
          )}
          {c.tarifas.map((t) => (
            <div key={t.tarifa_id} className="grid grid-cols-[1fr_5rem] items-center gap-3">
              <Label htmlFor={`cobro-${t.tarifa_id}`}>
                {t.concepto} · {formatoPesos(t.monto)}
              </Label>
              <Input
                id={`cobro-${t.tarifa_id}`}
                type="number"
                min={0}
                max={1000}
                value={cantidades[t.tarifa_id] ?? 0}
                onChange={(e) => setCantidades({ ...cantidades, [t.tarifa_id]: Math.max(0, Math.trunc(Number(e.target.value) || 0)) })}
              />
            </div>
          ))}
          <p role="alert" className="min-h-5 text-sd text-destructive">
            {error}
          </p>
          <Button type="submit" disabled={proponer.isPending}>
            Proponer cobros
          </Button>
        </form>
      )}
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
