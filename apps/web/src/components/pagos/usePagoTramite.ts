import { useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'

import { interpretarError } from '@/lib/api/cliente'
import { getPagoTramiteQueryKey, getPagoTramiteQueryOptions, useVerificarPago } from '@/lib/api/endpoints/pagos/pagos'

/**
 * Estado de pago del trámite y la re-consulta a Openpay («Ya pagué» o regreso del 3DS).
 * Pagado sin recibo aún: el worker lo firma en segundos y se consulta hasta que llegue.
 */
export function usePagoTramite(folio: string, onPagado?: () => void) {
  const queryClient = useQueryClient()
  const pago = useQuery({
    ...getPagoTramiteQueryOptions(folio),
    refetchInterval: (q) => (q.state.data?.data.orden?.estado === 'pagada' && !q.state.data.data.recibo ? 3000 : false),
  })
  const verificar = useVerificarPago()

  const refrescar = () => queryClient.invalidateQueries({ queryKey: getPagoTramiteQueryKey(folio) })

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

  return { pago, verificando: verificar.isPending, yaPague, refrescar }
}
