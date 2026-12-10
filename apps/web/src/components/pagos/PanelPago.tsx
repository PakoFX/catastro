import { Link } from '@tanstack/react-router'
import { Lock } from 'lucide-react'

import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { formatoPesos } from '@/lib/formato'

import { ExplicacionCobro } from './ExplicacionCobro'
import { PagoConfirmado } from './PagoConfirmado'
import { usePagoTramite } from './usePagoTramite'

/** Resumen del pago en el expediente: cuánto, si ya se pagó (con su recibo) y el acceso a la página de pago. */
export function PanelPago({ folio, tipoTramite, puedePagar, foliosListados }: {
  folio: string; tipoTramite: string; puedePagar: boolean; foliosListados?: readonly string[]
}) {
  const { pago, esperaAgotada, volverAConsultar } = usePagoTramite(folio)
  const p = pago.data?.data

  // Un movimiento anterior a los cobros (o sin cobros autorizados) no tiene nada que pagar.
  if (pago.isError && interpretarError(pago.error).status === 409) return null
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
      {!pagada && <ExplicacionCobro texto={p.explicacion} />}
      <p className="flex justify-between gap-4 font-semibold">
        <span>Total</span>
        <span className="text-sh1">{formatoPesos(p.monto)}</span>
      </p>
      {pagada ? (
        <PagoConfirmado
          folio={folio}
          tipoTramite={tipoTramite}
          recibo={p.recibo}
          reciboEnLista={!!p.recibo && foliosListados?.includes(p.recibo.folio)}
          esperaAgotada={esperaAgotada}
          onVolverAConsultar={volverAConsultar}
        />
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
