import { useQuery } from '@tanstack/react-query'

import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Panel } from '@/components/datos/Panel'
import { Skeleton } from '@/components/ui/skeleton'
import { getPagoTramiteQueryOptions } from '@/lib/api/endpoints/pagos/pagos'
import { formatoFecha, formatoPesos } from '@/lib/formato'

const METODOS = { card: 'Tarjeta', bank_account: 'Transferencia SPEI', store: 'Pago en tienda' }
const DEVOLUCIONES = {
  en_proceso: 'Devolución en proceso',
  hecha: 'Devolución hecha',
  sin_confirmacion: 'Sin confirmación de devolución',
}

export function HistorialPago({ folio }: { folio: string }) {
  const consulta = useQuery(getPagoTramiteQueryOptions(folio, {
    query: {
      refetchInterval: (q) => q.state.data?.data.historial?.some((cargo) => cargo.devolucion === 'en_proceso') ? 30_000 : false,
    },
  }))
  const cargos = consulta.data?.data.historial ?? []
  if (consulta.isPending) return <Skeleton className="h-24 w-full" />
  if (consulta.isError) return <ErrorConsulta consulta={consulta} />
  if (!cargos.length) return null

  return (
    <Panel titulo="Pago">
      <ul className="space-y-3">
        {cargos.map((cargo, indice) => (
          <li key={indice}>
            <p className="font-semibold">
              Pagado {formatoPesos(cargo.monto)}{cargo.devolucion && ` · ${DEVOLUCIONES[cargo.devolucion]}`}
            </p>
            <p className="text-sd text-muted-foreground">
              {METODOS[cargo.metodo]}{cargo.completado_en && ` · ${formatoFecha(cargo.completado_en)}`}
            </p>
          </li>
        ))}
      </ul>
    </Panel>
  )
}
