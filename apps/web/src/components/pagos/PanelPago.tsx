import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import { Building2, FileText, RefreshCw, Store } from 'lucide-react'
import { toast } from 'sonner'

import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { getPagoTramiteQueryKey, getPagoTramiteQueryOptions, useVerificarPago } from '@/lib/api/endpoints/pagos/pagos'
import { formatoPesos } from '@/lib/formato'
import { tarjetaDisponible } from '@/lib/openpay'

import { DialogoTarjeta } from './DialogoTarjeta'
import { SelloOpenpay } from './LogosPago'
import { InstruccionesCargo } from './InstruccionesCargo'
import { usePagar } from './usePagar'

/**
 * RF-PAG-01/03/04: cuánto cuesta (lo manda la API) y cómo pagar. El pago se confirma
 * re-consultando a Openpay (webhook o «Ya pagué»), nunca por lo que diga el navegador.
 */
export function PanelPago({
  folio,
  puedePagar,
  cargoRetorno,
  onPagado,
}: {
  folio: string
  puedePagar: boolean
  /** `?id=` con el que Openpay regresa del 3D Secure: se verifica una vez al llegar. */
  cargoRetorno?: string
  onPagado: () => void
}) {
  const queryClient = useQueryClient()
  // Pagado sin recibo aún: el worker lo firma en segundos; se consulta hasta que llegue.
  const pago = useQuery({
    ...getPagoTramiteQueryOptions(folio),
    refetchInterval: (q) => (q.state.data?.data.orden?.estado === 'pagada' && !q.state.data.data.recibo ? 3000 : false),
  })
  const pagar = usePagar(folio)
  const verificar = useVerificarPago()
  const p = pago.data?.data
  const pagada = p?.orden?.estado === 'pagada'
  const vivo = p?.cargos.find((c) => c.estado === 'in_progress' || c.estado === 'charge_pending')

  const refrescar = () => queryClient.invalidateQueries({ queryKey: getPagoTramiteQueryKey(folio) })

  async function iniciar(metodo: 'bank_account' | 'store') {
    try {
      await pagar.mutateAsync({ metodo })
      await refrescar()
    } catch (e) {
      toast.error(interpretarError(e).message)
    }
  }

  async function yaPague(openpayId: string) {
    try {
      const r = await verificar.mutateAsync({ folio, openpayId })
      queryClient.setQueryData(getPagoTramiteQueryKey(folio), { ...pago.data, data: r.data })
      if (r.data.orden?.estado === 'pagada') {
        toast.success('Pago confirmado por Openpay')
        onPagado()
      } else {
        toast.info('Openpay todavía no registra el pago; intenta en unos minutos')
      }
    } catch (e) {
      toast.error(interpretarError(e).message)
    }
  }

  const verificado = useRef(false)
  useEffect(() => {
    if (!cargoRetorno || verificado.current) return
    verificado.current = true
    void yaPague(cargoRetorno)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- solo al regresar del 3DS
  }, [cargoRetorno])

  if (pago.isError)
    return (
      <Panel titulo="Pago">
        <p role="alert" className="text-destructive">
          {interpretarError(pago.error).message}
        </p>
      </Panel>
    )
  if (!p) return <Skeleton className="h-48 w-full" />
  if (p.exento)
    return (
      <Panel titulo="Pago">
        <p role="status" className="rounded-md bg-success-bg p-3 text-success-fg">
          Exento de pago: el predio es un bien municipal, ejido o de una institución. Tu trámite pasa directo a firma.
        </p>
      </Panel>
    )
  return (
    <Panel titulo="Pago">
      <dl className="flex flex-col gap-1">
        {p.conceptos.map((c) => (
          <div key={c.descripcion} className="flex justify-between gap-4 text-sd">
            <dt>{c.descripcion}</dt>
            <dd>{formatoPesos(c.monto)}</dd>
          </div>
        ))}
        <div className="flex justify-between gap-4 border-t pt-2 font-semibold">
          <dt>Total</dt>
          <dd className="text-h3">{formatoPesos(p.monto)}</dd>
        </div>
      </dl>

      {pagada ? (
        <>
          <p role="status" className="rounded-md bg-success-bg p-3 text-success-fg">
            Pago confirmado. Tu trámite pasa a firma.
          </p>
          {p.recibo ? (
            <Button variant="outline" asChild>
              <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/recibo`} target="_blank" rel="noreferrer">
                <FileText aria-hidden /> Recibo oficial {p.recibo.folio}
              </a>
            </Button>
          ) : (
            <p role="status" className="text-sd text-muted-foreground">
              Generando tu recibo oficial…
            </p>
          )}
        </>
      ) : (
        puedePagar && (
          <>
            {vivo && (
              <>
                <InstruccionesCargo cargo={vivo} fechaLimite={p.orden?.fecha_limite} />
                <Button variant="outline" disabled={verificar.isPending} onClick={() => yaPague(vivo.openpay_id)}>
                  <RefreshCw aria-hidden /> {verificar.isPending ? 'Consultando…' : 'Ya pagué: verificar'}
                </Button>
              </>
            )}
            <p className="text-sd text-muted-foreground">{vivo ? '¿Prefieres otro método?' : 'Elige cómo pagar:'}</p>
            <div className="flex flex-wrap gap-2">
              {tarjetaDisponible && <DialogoTarjeta folio={folio} onCargo={refrescar} />}
              <Button variant={vivo || tarjetaDisponible ? 'outline' : 'default'} disabled={pagar.isPending} onClick={() => iniciar('bank_account')}>
                <Building2 aria-hidden /> Transferencia SPEI
              </Button>
              <Button variant="outline" disabled={pagar.isPending} onClick={() => iniciar('store')}>
                <Store aria-hidden /> Pago en tienda
              </Button>
            </div>
            <SelloOpenpay />
          </>
        )
      )}
    </Panel>
  )
}
