import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Search } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Chip } from '@/components/datos/Chip'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { interpretarError } from '@/lib/api/cliente'
import { getReciboOficialQueryKey, getReciboOficialQueryOptions, useCancelarRecibo, usePedirCancelacionRecibo } from '@/lib/api/endpoints/pagos/pagos'
import { folioRecibo } from '@/lib/esquemas/comunes'
import { formatoFecha, formatoPesos } from '@/lib/formato'

import { chipRecibo, errorBusqueda } from './estadoRecibo'

const esquema = z.object({ folio: folioRecibo })

/**
 * RF-PAG-07: el Gestor busca un recibo por su folio y pide cancelarlo; el Director autoriza o rechaza (queda en la bitácora).
 * Los datos y el renglón de estado siempre están: al buscar o cancelar solo cambian sus valores.
 */
export function CancelarRecibo({ decide, pendientes }: { decide: boolean; pendientes: string[] }) {
  const queryClient = useQueryClient()
  const [folio, setFolio] = useState<string>()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { folio: '' } })
  const recibo = useQuery({ ...getReciboOficialQueryOptions(folio ?? ''), enabled: !!folio, retry: false })
  const cancelar = useCancelarRecibo()
  const pedir = usePedirCancelacionRecibo()
  const r = folio ? recibo.data?.data : undefined
  const chip = chipRecibo(r?.estado)

  async function guardar(accion: (folio: string) => Promise<{ data: NonNullable<typeof r> }>, mensaje: string) {
    if (!folio) return
    const { data } = await accion(folio)
    queryClient.setQueryData(getReciboOficialQueryKey(folio), { ...recibo.data, data })
    toast.success(mensaje)
  }

  let estado: ReactNode
  if (!folio) estado = <p className="text-muted-foreground">Escribe el folio del recibo para ver qué ampara.</p>
  else if (recibo.isLoading) estado = <p className="text-muted-foreground">Buscando {folio}…</p>
  else if (recibo.isError)
    estado = (
      <p role="alert" className="text-destructive">
        {errorBusqueda(interpretarError(recibo.error))}
      </p>
    )
  else if (r?.estado === 'vigente' && decide && r.cancelacion_pedida)
    estado = (
      <div className="flex flex-wrap items-center gap-3">
        <p className="line-clamp-2 min-w-0 flex-1">Se pidió cancelarlo: {r.cancelacion_pedida}</p>
        {([true, false] as const).map((autoriza) => (
          <DialogoMotivo
            key={String(autoriza)}
            disparador={<Button variant={autoriza ? 'destructive' : 'outline'}>{autoriza ? 'Autorizar cancelación' : 'Rechazar'}</Button>}
            titulo={`${autoriza ? 'Cancelar el recibo' : 'Rechazar la cancelación de'} ${r.folio}`}
            descripcion={
              autoriza
                ? 'Se cancelan el recibo y su documento firmado y se avisa al solicitante por correo; el trámite, la cédula y el pago no cambian.'
                : 'El recibo sigue vigente. El motivo queda en la bitácora.'
            }
            confirmar={autoriza ? 'Cancelar recibo' : 'Rechazar'}
            minimo={5}
            accion={(motivo) =>
              guardar((f) => cancelar.mutateAsync({ folio: f, data: { autoriza, motivo } }), autoriza ? `Recibo ${r.folio} cancelado` : 'Solicitud rechazada')
            }
          />
        ))}
      </div>
    )
  else if (r?.estado === 'vigente' && (decide || r.cancelacion_pedida))
    estado = (
      <p role="status" className="line-clamp-2 text-muted-foreground">
        {r.cancelacion_pedida ? 'La cancelación espera al Director.' : 'Nadie ha pedido cancelarlo.'}
      </p>
    )
  else if (r?.estado === 'vigente')
    estado = (
      <DialogoMotivo
        disparador={<Button variant="destructive">Pedir cancelación</Button>}
        titulo={`Pedir cancelar el recibo ${r.folio}`}
        descripcion="Explica por qué se debe cancelar; queda en la bitácora. El Director decide."
        confirmar="Pedir cancelación"
        minimo={5}
        accion={(motivo) => guardar((f) => pedir.mutateAsync({ folio: f, data: { motivo } }), 'Solicitud enviada al Director')}
      />
    )
  else if (r)
    estado = (
      <p role="status" className="line-clamp-2">
        Cancelado el {formatoFecha(r.cancelado_en)}: {r.motivo_cancelacion}
      </p>
    )

  return (
    <Panel titulo="Cancelar un recibo oficial">
      <Form {...form}>
        <form onSubmit={form.handleSubmit((v) => setFolio(v.folio))} className="flex flex-col gap-3 sm:max-w-sm">
          <Campo control={form.control} name="folio" etiqueta="Folio del recibo" placeholder="REC-2026-0000451" className="font-mono" />
          <Button type="submit" variant="outline" className="self-start">
            <Search aria-hidden /> Buscar recibo
          </Button>
        </form>
      </Form>
      <div className="flex min-h-6 flex-wrap items-center gap-1.5 text-sd text-muted-foreground">
        {pendientes.length > 0 && (
          <>
            <span>En espera del Director:</span>
            {pendientes.map((f) => (
              <Button
                key={f}
                type="button"
                variant="outline"
                size="sm"
                className="h-auto px-2 py-0.5 font-mono text-sd"
                onClick={() => {
                  form.setValue('folio', f, { shouldValidate: true })
                  setFolio(f)
                }}
              >
                {f}
              </Button>
            ))}
          </>
        )}
      </div>
      <dl className="grid gap-4 sm:grid-cols-4">
        {/* Misma fuente con y sin dato: el renglón no cambia de alto. */}
        <Dato t="Trámite">
          <span className="font-mono">{r?.folio_tramite ?? '—'}</span>
        </Dato>
        <Dato t="Monto">{r ? formatoPesos(r.monto) : '—'}</Dato>
        <Dato t="Emitido">{r ? formatoFecha(r.emitido_en) : '—'}</Dato>
        <Dato t="Estado">
          <Chip tono={chip.tono}>{chip.texto}</Chip>
        </Dato>
      </dl>
      <div className="flex min-h-12 items-center">{estado}</div>
    </Panel>
  )
}

function Dato({ t, children }: { t: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-0.5">
      <dt className="text-sd text-muted-foreground">{t}</dt>
      <dd className="min-h-6">{children}</dd>
    </div>
  )
}
