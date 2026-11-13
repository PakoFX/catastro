import { Link } from '@tanstack/react-router'
import { Lock } from 'lucide-react'

import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { formatoPesos } from '@/lib/formato'

import { EnlaceRecibo } from './EnlaceRecibo'
import { usePagoTramite } from './usePagoTramite'

/** Resumen del pago en el expediente: cuánto, si ya se pagó (con su recibo) y el acceso a la página de pago. */
export function PanelPago({ folio, puedePagar }: { folio: string; puedePagar: boolean }) {
  const { pago } = usePagoTramite(folio)
  const p = pago.data?.data

  if (pago.isError)
    return (
      <Panel titulo="Pago">
        <p role="alert" className="text-destructive">
          {interpretarError(pago.error).message}
        </p>
      </Panel>
    )
  if (!p) return <Skeleton className="h-32 w-full" />
  if (p.exento)
    return (
      <Panel titulo="Pago">
        <p role="status" className="rounded-md bg-success-bg p-3 text-success-fg">
          Exento de pago: el predio es un bien municipal, ejido o de una institución. Tu trámite pasa directo a firma.
        </p>
      </Panel>
    )
  const pagada = p.orden?.estado === 'pagada'
  return (
    <Panel titulo="Pago">
      <p className="flex justify-between gap-4 font-semibold">
        <span>Total</span>
        <span className="text-h3">{formatoPesos(p.monto)}</span>
      </p>
      {pagada ? (
        <>
          <p role="status" className="rounded-md bg-success-bg p-3 text-success-fg">
            Pago confirmado. Tu trámite pasa a firma.
          </p>
          <EnlaceRecibo folio={folio} recibo={p.recibo} />
        </>
      ) : (
        puedePagar && (
          <Button asChild className="self-start">
            <Link to="/mis-tramites/$folio/pago" params={{ folio }}>
              <Lock aria-hidden /> {p.cargos.length ? 'Continuar con el pago' : `Pagar ${formatoPesos(p.monto)}`}
            </Link>
          </Button>
        )
      )}
    </Panel>
  )
}
