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
import { getReciboOficialQueryKey, getReciboOficialQueryOptions, useCancelarRecibo } from '@/lib/api/endpoints/pagos/pagos'
import { folioRecibo } from '@/lib/esquemas/comunes'
import { formatoFecha, formatoPesos } from '@/lib/formato'

import { chipRecibo, errorBusqueda } from './estadoRecibo'

const esquema = z.object({ folio: folioRecibo })

/**
 * RF-PAG-07: Caja busca un recibo oficial por su folio y lo cancela con justificación (queda en la bitácora).
 * Los datos y el renglón de estado siempre están: al buscar o cancelar solo cambian sus valores.
 */
export function CancelarRecibo() {
  const queryClient = useQueryClient()
  const [folio, setFolio] = useState<string>()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { folio: '' } })
  const recibo = useQuery({ ...getReciboOficialQueryOptions(folio ?? ''), enabled: !!folio, retry: false })
  const cancelar = useCancelarRecibo()
  const r = folio ? recibo.data?.data : undefined
  const chip = chipRecibo(r?.estado)

  async function anular(motivo: string) {
    if (!folio) return
    const hecho = await cancelar.mutateAsync({ folio, data: { motivo } })
    queryClient.setQueryData(getReciboOficialQueryKey(folio), { ...recibo.data, data: hecho.data })
    toast.success(`Recibo ${hecho.data.folio} cancelado`)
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
  else if (r?.estado === 'vigente')
    estado = (
      <DialogoMotivo
        disparador={<Button variant="destructive">Cancelar recibo</Button>}
        titulo={`Cancelar el recibo ${r.folio}`}
        descripcion="Explica por qué se cancela; queda en la bitácora. Se cancelan el recibo y su documento firmado y se avisa al solicitante por correo; el trámite, la cédula y el pago no cambian."
        confirmar="Cancelar recibo"
        minimo={5}
        accion={anular}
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
