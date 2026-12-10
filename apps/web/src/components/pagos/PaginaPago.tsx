import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Building2, CreditCard, FileText, Lock, RefreshCw, Store } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { formatoPesos } from '@/lib/formato'
import { tarjetaDisponible } from '@/lib/openpay'

import { FORMULARIO_TARJETA, FormularioTarjeta } from './FormularioTarjeta'
import { InstruccionesCargo } from './InstruccionesCargo'
import { SelloOpenpay } from './LogosPago'
import { OpcionPago } from './OpcionPago'
import { PagoConfirmado } from './PagoConfirmado'
import { ResumenOrden } from './ResumenOrden'
import { usePagar } from './usePagar'
import { usePagoTramite } from './usePagoTramite'

type Metodo = 'card' | 'bank_account' | 'store'

/**
 * RF-PAG-01..04 (prototipo Pago): elegir método a la izquierda, orden de pago y botón a la
 * derecha. El pago se confirma re-consultando a Openpay, nunca por lo que diga el navegador.
 */
export function PaginaPago({ folio, tipoTramite, cargoRetorno, onPagado }: { folio: string; tipoTramite: string; cargoRetorno?: string; onPagado: () => void }) {
  const { pago, verificando, yaPague, refrescar, esperaAgotada, volverAConsultar } = usePagoTramite(folio, onPagado)
  const pagar = usePagar(folio)
  const [metodo, setMetodo] = useState<Metodo>(tarjetaDisponible ? 'card' : 'bank_account')
  const [tokenizando, setTokenizando] = useState(false)

  const verificado = useRef(false)
  useEffect(() => {
    if (!cargoRetorno || verificado.current) return
    verificado.current = true
    void yaPague(cargoRetorno)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- solo al regresar del 3DS
  }, [cargoRetorno])

  async function iniciar(m: 'bank_account' | 'store') {
    try {
      const cargo = await pagar.mutateAsync({ metodo: m })
      await refrescar()
      if (cargo.data.estado === 'completed') onPagado()
    } catch (e) {
      toast.error(interpretarError(e).message)
    }
  }

  if (pago.isError) return <ErrorConsulta consulta={pago} />
  const p = pago.data?.data
  if (!p) return <EsqueletoPago />
  if (p.exento)
    return (
      <p role="status" className="rounded-md bg-success-bg p-4 text-success-fg">
        Exento de pago: el predio es un bien municipal, ejido o de una institución. Tu trámite pasa directo a firma.
      </p>
    )

  const pagada = p.orden?.estado === 'pagada'
  const vivo = p.cargos.find((c) => c.estado === 'in_progress' || c.estado === 'charge_pending')
  const ocupado = pagar.isPending || tokenizando
  const elegir = (v: string) => setMetodo(v as Metodo)

  return (
    <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
      <section className="flex flex-col gap-3" aria-labelledby={pagada ? 'pago-confirmado' : 'como-pagar'}>
        {pagada ? (
          <>
            <h2 id="pago-confirmado" className="sr-only">Pago confirmado</h2>
            <PagoConfirmado folio={folio} tipoTramite={tipoTramite} recibo={p.recibo} esperaAgotada={esperaAgotada} onVolverAConsultar={volverAConsultar} />
          </>
        ) : (
          <>
            <h2 id="como-pagar" className="text-sh1">
              ¿Cómo quieres pagar?
            </h2>
            <div role="radiogroup" aria-labelledby="como-pagar" className="flex flex-col gap-3">
              {tarjetaDisponible && (
                <OpcionPago
                  valor="card"
                  elegido={metodo === 'card'}
                  onElegir={elegir}
                  icono={CreditCard}
                  titulo="Tarjeta de crédito o débito"
                  descripcion="Confirmación inmediata. Tu banco puede pedirte autenticación 3D Secure."
                >
                  <FormularioTarjeta folio={folio} onCargo={refrescar} onEnviando={setTokenizando} />
                </OpcionPago>
              )}
              <OpcionPago
                valor="bank_account"
                elegido={metodo === 'bank_account'}
                onElegir={elegir}
                icono={Building2}
                titulo="Transferencia SPEI"
                descripcion="Te damos una CLABE de referencia. Se confirma en segundos."
              />
              <OpcionPago
                valor="store"
                elegido={metodo === 'store'}
                onElegir={elegir}
                icono={Store}
                titulo="Efectivo en tienda"
                descripcion="Te damos un código de barras. Se confirma en 24 a 72 horas."
              />
            </div>
            <SelloOpenpay />
          </>
        )}
      </section>

      <ResumenOrden folio={folio} pago={p}>
        {!pagada &&
          (metodo === 'card' ? (
            <Button type="submit" form={FORMULARIO_TARJETA} disabled={ocupado}>
              <Lock aria-hidden /> {ocupado ? 'Procesando…' : `Pagar ${formatoPesos(p.monto)}`}
            </Button>
          ) : (
            <Button disabled={ocupado} onClick={() => iniciar(metodo)}>
              <Lock aria-hidden /> {ocupado ? 'Generando…' : `Pagar ${formatoPesos(p.monto)}`}
            </Button>
          ))}
      </ResumenOrden>
      {!pagada && vivo && (
        // Celda propia del grid: en teléfono va DESPUÉS de la orden, así no la empuja.
        <section className="flex flex-col gap-3 lg:col-start-1" aria-label="Pago en curso">
          <h2 className="text-sh1">Pago en curso</h2>
          <InstruccionesCargo cargo={vivo} fechaLimite={p.orden?.fecha_limite} />
          <div className="flex flex-wrap gap-3">
            <Button variant="outline" disabled={verificando} onClick={() => yaPague(vivo.openpay_id)}>
              <RefreshCw aria-hidden /> {verificando ? 'Consultando…' : 'Ya pagué: verificar'}
            </Button>
            {p.orden?.estado === 'pendiente' && (
              <Button variant="outline" asChild>
                <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/orden-pago`} target="_blank" rel="noreferrer">
                  <FileText aria-hidden /> Orden de pago
                  <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
                </a>
              </Button>
            )}
          </div>
        </section>
      )}
    </div>
  )
}

/** Mismo acomodo que la página cargada: dos columnas con alturas parecidas. */
export function EsqueletoPago() {
  return (
    <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
      <Skeleton className="h-[30rem] w-full" />
      <Skeleton className="h-80 w-full" />
    </div>
  )
}
