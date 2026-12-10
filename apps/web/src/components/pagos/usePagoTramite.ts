import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { toast } from 'sonner'

import { interpretarError } from '@/lib/api/cliente'
import { getPagoTramiteQueryKey, getPagoTramiteQueryOptions, getRecibosTramiteQueryKey, useVerificarPago } from '@/lib/api/endpoints/pagos/pagos'

import { TOPE_MS, intervaloRecibo } from './esperaRecibo'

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
    refetchInterval: (q) => intervaloRecibo(q.state.data?.data.orden?.estado === 'pagada', !!q.state.data?.data.recibo, agotada),
  })
  const esperando = pago.data?.data.orden?.estado === 'pagada' && !pago.data.data.recibo
  const folioRecibo = pago.data?.data.recibo?.folio
  useEffect(() => {
    if (folioRecibo) void queryClient.invalidateQueries({ queryKey: getRecibosTramiteQueryKey(folio) })
  }, [folio, folioRecibo, queryClient])
  useEffect(() => {
    if (!esperando) return
    const t = setTimeout(() => setAgotada(true), TOPE_MS)
    return () => clearTimeout(t)
  }, [esperando, ronda])
  const verificar = useVerificarPago()

  const refrescar = () => queryClient.invalidateQueries({ queryKey: getPagoTramiteQueryKey(folio) })

  function volverAConsultar() {
    setAgotada(false)
    setRonda((r) => r + 1)
    void refrescar()
  }

  async function yaPague(openpayId: string) {
    try {
      const r = await verificar.mutateAsync({ folio, openpayId })
      queryClient.setQueryData(getPagoTramiteQueryKey(folio), { ...pago.data, data: r.data })
      if (r.data.orden?.estado === 'pagada') {
        toast.success('Pago confirmado por Openpay')
        onPagado?.()
      } else {
        toast.info('Openpay todavía no registra el pago; intenta en unos minutos')
      }
    } catch (e) {
      toast.error(interpretarError(e).message)
    }
  }

  return { pago, verificando: verificar.isPending, yaPague, refrescar, esperaAgotada: esperando && agotada, volverAConsultar }
}
