import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { toast } from 'sonner'

import { getPagoTramiteQueryKey, getPagoTramiteQueryOptions, getRecibosTramiteQueryKey, useVerificarIntentoPago, useVerificarPago } from '@/lib/api/endpoints/pagos/pagos'
import type { PagoTramiteOutput } from '@/lib/api/modelos'

import { errorCobro } from './errorCobro'
import { TOPE_MS, intervaloRecibo } from './esperaRecibo'

function reciboDeOrden(pago?: PagoTramiteOutput) {
  // Durante una actualización, una API anterior todavía devuelve solo el recibo del trámite.
  return pago?.confirmacion === undefined ? pago?.recibo : pago.confirmacion?.recibo
}

/**
 * Estado de pago del trámite y la re-consulta a Openpay («Ya pagué» o regreso del 3DS).
 * Pagado sin recibo aún: el worker lo firma en segundos y se consulta cada 3 s hasta que llegue, con un tope
 * de 2 minutos; después se deja de preguntar (`esperaAgotada`) y `volverAConsultar` reinicia la espera.
 */
export function usePagoTramite(folio: string, onPagado?: () => void) {
  const queryClient = useQueryClient()
  const [agotada, setAgotada] = useState(false)
  const [ronda, setRonda] = useState(0)
  const pago = useQuery({
    ...getPagoTramiteQueryOptions(folio),
    refetchInterval: (q) => intervaloRecibo(q.state.data?.data.orden?.estado === 'pagada', !!reciboDeOrden(q.state.data?.data), agotada),
  })
  const recibo = reciboDeOrden(pago.data?.data)
  const esperando = pago.data?.data.orden?.estado === 'pagada' && !recibo
  const folioRecibo = recibo?.folio
  useEffect(() => {
    if (folioRecibo) void queryClient.invalidateQueries({ queryKey: getRecibosTramiteQueryKey(folio) })
  }, [folio, folioRecibo, queryClient])
  useEffect(() => {
    if (!esperando) return
    const t = setTimeout(() => setAgotada(true), TOPE_MS)
    return () => clearTimeout(t)
  }, [esperando, ronda])
  const verificar = useVerificarPago()
  const verificarIntento = useVerificarIntentoPago()

  const refrescar = () => queryClient.invalidateQueries({ queryKey: getPagoTramiteQueryKey(folio) })

  function volverAConsultar() {
    setAgotada(false)
    setRonda((r) => r + 1)
    void refrescar()
  }

  async function yaPague(openpayId: string, retorno3ds = false) {
    try {
      const r = await verificar.mutateAsync({ folio, openpayId, params: retorno3ds ? { retorno_3ds: true } : undefined })
      queryClient.setQueryData(getPagoTramiteQueryKey(folio), { ...pago.data, data: r.data })
      const cargo = r.data.cargos.find((c) => c.openpay_id === openpayId)
      if (cargo?.estado === 'failed') {
        toast.error(cargo.motivo_rechazo ?? 'El pago no se completó.')
      } else if (cargo?.estado === 'cancelled' || cargo?.estado === 'refunded') {
        toast.info(cargo.estado === 'cancelled' ? 'El cargo se canceló.' : 'El cargo fue devuelto.')
      } else if (cargo?.estado === 'completed' && r.data.orden?.estado === 'pagada') {
        toast.success(cargo.metodo === 'card' ? 'Pago confirmado por Openpay' : 'Pago registrado en el entorno de pruebas')
        onPagado?.()
      } else if (cargo?.estado === 'completed' && r.data.orden?.estado === 'expirada') {
        toast.info('Openpay confirmó el cargo, pero la orden venció. El pago requiere revisión operativa.')
      } else if (cargo?.estado === 'completed') {
        toast.info('Openpay registró el cargo. La orden sigue en revisión.')
      } else if (cargo?.metodo === 'card' && cargo.estado === 'charge_pending') {
        toast.info('La autenticación 3D Secure sigue pendiente.')
      } else {
        toast.info('Openpay todavía no registra el pago; intenta en unos minutos')
      }
    } catch (e) {
      toast.error(errorCobro(e).mensaje)
    }
  }

  async function consultarIntento() {
    const r = await verificarIntento.mutateAsync({ folio })
    queryClient.setQueryData(getPagoTramiteQueryKey(folio), { ...pago.data, data: r.data })
    return r.data
  }

  return { pago, recibo, verificando: verificar.isPending || verificarIntento.isPending, yaPague, consultarIntento,
    refrescar, esperaAgotada: esperando && agotada, volverAConsultar }
}
