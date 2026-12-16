import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { ArrowLeft, Building2, CreditCard, FileText, Lock, RefreshCw, Store } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import type { CargoCreadoOutput, DetalleTramiteOutput } from '@/lib/api/modelos'
import { formatoPesos } from '@/lib/formato'
import { tarjetaDisponible } from '@/lib/openpay'

import { errorCobro } from './errorCobro'
import { FORMULARIO_TARJETA, FormularioTarjeta } from './FormularioTarjeta'
import { InstruccionesCargo } from './InstruccionesCargo'
import { SelloOpenpay } from './LogosPago'
import { OpcionPago } from './OpcionPago'
import { PagoConfirmado } from './PagoConfirmado'
import { ResumenOrden } from './ResumenOrden'
import { SiguientePasoPago } from './SiguientePasoPago'
import { usePagar } from './usePagar'
import { usePagoTramite } from './usePagoTramite'

type Metodo = 'card' | 'bank_account' | 'store'

function otroMetodo(actual: string): Metodo {
  if (actual === 'bank_account') return tarjetaDisponible ? 'card' : 'store'
  if (actual === 'store') return tarjetaDisponible ? 'card' : 'bank_account'
  return 'bank_account'
}

/**
 * RF-PAG-01..04 (prototipo Pago): elegir método a la izquierda, orden de pago y botón a la
 * derecha. El pago se confirma re-consultando a Openpay, nunca por lo que diga el navegador.
 */
export function PaginaPago({ tramite, cargoRetorno, onPagado }: { tramite: DetalleTramiteOutput; cargoRetorno?: string; onPagado: () => void }) {
  const { folio } = tramite
  const { pago, recibo, verificando, yaPague, consultarIntento, refrescar, esperaAgotada, volverAConsultar } = usePagoTramite(folio, onPagado)
  const pagar = usePagar(folio)
  const [metodo, setMetodo] = useState<Metodo>(tarjetaDisponible ? 'card' : 'bank_account')
  const [tokenizando, setTokenizando] = useState(false)
  const [cambiandoMetodo, setCambiandoMetodo] = useState(false)
  const [cargoActivoId, setCargoActivoId] = useState<string | null>(null)
  const [mensajeVerificacion, setMensajeVerificacion] = useState<string | null>(null)

  const pagoEnCursoRef = useRef<HTMLElement | null>(null)
  const desplazarA = useRef<string | null>(null)
  const verificado = useRef<string | null>(null)
  const cargoTarjetaRetornado = pago.data?.data.cargos.find((c) => c.metodo === 'card' && c.openpay_id === cargoRetorno)?.openpay_id
  useEffect(() => {
    if (!cargoTarjetaRetornado || verificado.current === cargoTarjetaRetornado) return
    verificado.current = cargoTarjetaRetornado
    void yaPague(cargoTarjetaRetornado, true)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- solo al regresar del 3DS
  }, [cargoTarjetaRetornado])

  const p = pago.data?.data
  const pagada = p ? p.orden?.estado === 'pagada' : undefined
  const mostrarVerificacion = Boolean(p?.verificacion_pendiente || mensajeVerificacion)
  const cargoConfirmadoConOrdenVencida = p?.orden?.estado === 'expirada' && p.cargos.some((c) => c.estado === 'completed')
  // El backend devuelve `cargos` ordenados por `pago_id DESC`; conservamos ese orden exacto.
  const cargosVivos = (p?.cargos ?? []).filter((c) => c.estado === 'in_progress' || c.estado === 'charge_pending')
  const vivo = (cargoActivoId ? cargosVivos.find((c) => c.openpay_id === cargoActivoId) : undefined) ?? cargosVivos[0]
  const mostrandoEnCurso = !pagada && Boolean(vivo) && !cambiandoMetodo

  const eraPagada = useRef<boolean | undefined>(undefined)
  useEffect(() => {
    if (pagada === undefined) return
    if (eraPagada.current === false && pagada) onPagado()
    eraPagada.current = pagada
  }, [pagada, onPagado])

  useEffect(() => {
    if (!mostrandoEnCurso || !vivo || desplazarA.current !== vivo.openpay_id) return
    desplazarA.current = null
    pagoEnCursoRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }, [mostrandoEnCurso, vivo])

  async function iniciar(m: 'bank_account' | 'store') {
    const existente = cargosVivos.find((c) => c.metodo === m)
    if (existente) {
      setCargoActivoId(existente.openpay_id)
      desplazarA.current = existente.openpay_id
      setCambiandoMetodo(false)
      return
    }
    try {
      const cargo = await pagar.mutateAsync({ metodo: m })
      if (cargo.data.estado === 'completed') {
        setCambiandoMetodo(false)
        setCargoActivoId(null)
        await refrescar()
        return
      }
      setCargoActivoId(cargo.data.openpay_id)
      desplazarA.current = cargo.data.openpay_id
      setCambiandoMetodo(false)
      await refrescar()
      toast.success(
        m === 'bank_account'
          ? 'Generamos tu CLABE para transferencia SPEI'
          : 'Generamos tu referencia para pagar en tienda',
      )
    } catch (e) {
      const error = errorCobro(e)
      if (error.verificar) setMensajeVerificacion(error.mensaje)
      else toast.error(error.mensaje)
    }
  }

  async function verificarIntento() {
    try {
      const resultado = await consultarIntento()
      setMensajeVerificacion(resultado.verificacion_pendiente
        ? 'Openpay aún no confirma el resultado. El intento queda en revisión.'
        : null)
      if (!resultado.verificacion_pendiente) setCambiandoMetodo(false)
    } catch (e) {
      setMensajeVerificacion(errorCobro(e).mensaje)
    }
  }

  async function trasCargoTarjeta(cargo: CargoCreadoOutput) {
    setCambiandoMetodo(false)
    if (cargo.estado === 'completed') {
      setCargoActivoId(null)
    } else {
      setCargoActivoId(cargo.openpay_id)
      desplazarA.current = cargo.openpay_id
    }
    await refrescar()
  }

  function abrirCambioMetodo() {
    if (!vivo) return
    setCargoActivoId(vivo.openpay_id)
    setMetodo(otroMetodo(vivo.metodo))
    setCambiandoMetodo(true)
  }

  if (pago.isError) return <ErrorConsulta consulta={pago} />
  if (!p) return <EsqueletoPago />
  if (p.exento)
    return (
      <p role="status" className="rounded-md bg-success-bg p-4 text-success-fg">
        Exento de pago: el predio es un bien municipal, ejido o de una institución. Tu trámite pasa directo a firma.
      </p>
    )

  const ocupado = pagar.isPending || tokenizando
  const elegir = (v: string) => setMetodo(v as Metodo)

  return (
    // En pantalla grande las dos columnas son tarjetas con el mismo borde y relleno: los títulos quedan a la misma altura.
    // En teléfono no: el relleno angostaba el formulario y el error de la tarjeta ocupaba otro renglón (empujaba lo de abajo).
    <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_24rem]">
      <section
        ref={mostrandoEnCurso ? pagoEnCursoRef : undefined}
        className="flex min-w-0 flex-col gap-3 lg:rounded-xl lg:border lg:bg-card lg:p-5 lg:shadow-sm"
        aria-labelledby={pagada ? 'pago-confirmado' : mostrarVerificacion ? 'verificar-intento' : mostrandoEnCurso ? 'pago-en-curso' : 'como-pagar'}
      >
        {pagada ? (
          <>
            <h2 id="pago-confirmado" className="sr-only">Pago confirmado</h2>
            <PagoConfirmado folio={folio} pago={p} recibo={recibo} reciboPrincipal={tramite.tipo === 'predial'} esperaAgotada={esperaAgotada} onVolverAConsultar={volverAConsultar}>
              <SiguientePasoPago tramite={tramite} />
            </PagoConfirmado>
          </>
        ) : mostrarVerificacion ? (
          <>
            <h2 id="verificar-intento" className="text-sh1">Pago por verificar</h2>
            <p role="alert" className="min-h-10">
              {cargoConfirmadoConOrdenVencida
                ? 'Openpay confirmó el cargo, pero la orden venció. El pago requiere revisión operativa.'
                : mensajeVerificacion ?? 'Verifica el resultado del intento anterior antes de volver a pagar.'}
            </p>
            <Button variant="outline" className="self-start" disabled={verificando} onClick={() => void verificarIntento()}>
              <RefreshCw aria-hidden /> {verificando ? 'Consultando…' : 'Verificar intento'}
            </Button>
          </>
        ) : mostrandoEnCurso && vivo ? (
          <>
            <h2 id="pago-en-curso" className="text-sh1">
              Pago en curso
            </h2>
            <InstruccionesCargo cargo={vivo} fechaLimite={p.orden?.fecha_limite} />
            {vivo.metodo === 'card' && vivo.estado === 'charge_pending' && (
              <div className="flex flex-wrap items-center gap-3">
                <p role="status">La autenticación 3D Secure sigue pendiente.</p>
                {p.url_3ds && p.orden?.estado === 'pendiente' && (
                  <Button variant="outline" asChild><a href={p.url_3ds}>Continuar autenticación</a></Button>
                )}
              </div>
            )}
            <div className="flex flex-wrap gap-3">
              <Button variant="outline" disabled={verificando} onClick={() => yaPague(vivo.openpay_id)}>
                <RefreshCw aria-hidden /> {vivo.metodo === 'card' ? (verificando ? 'Consultando…' : 'Ya pagué: verificar') : verificando ? 'Confirmando…' : 'Ya pagué'}
              </Button>
              {p.orden?.estado === 'pendiente' && (
                <Button variant="outline" asChild>
                  <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/orden-pago`} target="_blank" rel="noreferrer">
                    <FileText aria-hidden /> Orden de pago
                    <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
                  </a>
                </Button>
              )}
              {vivo.metodo !== 'card' && (
                <Button variant="outline" onClick={abrirCambioMetodo}>Usar otra forma de pago</Button>
              )}
            </div>
          </>
        ) : (
          <>
            <h2 id="como-pagar" className="text-sh1">
              ¿Cómo quieres pagar?
            </h2>
            {vivo && (
              <div role="note" className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-border bg-muted/50 p-3 text-sd">
                <p className="text-muted-foreground">
                  Tienes un pago pendiente. La referencia anterior se cancelará localmente cuando se complete el nuevo pago.
                </p>
                <Button variant="outline" size="sm" onClick={() => setCambiandoMetodo(false)}>
                  <ArrowLeft aria-hidden /> Volver al pago en curso
                </Button>
              </div>
            )}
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
                  <FormularioTarjeta folio={folio} onCargo={trasCargoTarjeta} onEnviando={setTokenizando} onVerificar={setMensajeVerificacion} />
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
          !mostrarVerificacion &&
          !mostrandoEnCurso &&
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
    </div>
  )
}

/** Mismo acomodo que la página cargada: dos columnas con alturas parecidas. */
export function EsqueletoPago() {
  return (
    <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_24rem]">
      <Skeleton className="h-[30rem] w-full" />
      <Skeleton className="h-80 w-full" />
    </div>
  )
}
