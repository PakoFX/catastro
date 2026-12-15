import { Link } from '@tanstack/react-router'
import { ArrowRight, FileCheck2, FileText, Layers, MapPinOff, PanelsTopLeft, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'
import { toast } from 'sonner'

import { AvisoMovimientoEnCurso } from '@/components/predios/AvisoMovimientoEnCurso'
import { DialogoMovimiento } from '@/components/predios/DialogoMovimiento'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useSolicitar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { useEnvioUnico } from '@/lib/envio'
import { FICHAS_SERVICIOS, type TipoServicio } from '@/lib/fichas-servicios'
import { PERMISOS_MIS_TRAMITES, tieneAlgunPermiso } from '@/lib/roles'
import { cn } from '@/lib/utils'

const ICONOS = { cedula: FileText, no_adeudo: FileCheck2, recibos: ReceiptText, fusion: Layers, subdivision: PanelsTopLeft, baja: MapPinOff }
const cuadricula = 'grid min-w-0 gap-4 md:grid-cols-2 lg:gap-6'
const boton = 'h-auto min-h-12 max-w-full justify-start px-4 text-left whitespace-normal'

/** Trámites y movimientos que se pueden iniciar sobre el predio elegido. */
export function TramitesDelPredio({
  predio: { uuid: predio, propio, movimiento_folio: enCurso, movimiento_tipo: tipoEnCurso },
  predios,
  permisos,
  onSolicitado,
  elegido,
}: {
  predio: MiPredioOutput
  predios: MiPredioOutput[]
  permisos: string[]
  onSolicitado: (t: DetalleTramiteOutput) => void
  elegido?: TipoServicio
}) {
  const solicitar = useSolicitar()
  const puedeMover = permisos.includes('tramite:solicitar:propios')
  // EVE-1: solo el dueño vigente mueve el predio; quien lo sigue o lo tiene por instrumento solo pide documentos.
  const documentos = tieneAlgunPermiso({ permisos }, PERMISOS_MIS_TRAMITES)
    ? (['cedula', 'no_adeudo'] as const).filter((tipo) => !elegido || elegido === tipo)
    : []
  const movimientos = puedeMover ? (['fusion', 'subdivision', 'baja'] as const).filter((tipo) => !elegido || elegido === tipo) : []
  const recibos = !elegido || elegido === 'recibos'
  // #641: una fusión, subdivisión o baja abierta frena otro movimiento; el cambio de propietario lo revisa el servidor.
  const movimientoAbierto = enCurso && tipoEnCurso !== 'cambio_propietario' ? enCurso : undefined

  const unaVez = useEnvioUnico()

  // #650: un doble clic pedía dos trámites; el candado deja pasar solo el primero.
  const pedir = (tipo: 'cedula' | 'no_adeudo') => unaVez(async () => {
    try {
      const { data } = await solicitar.mutateAsync({ data: { tipo, predio } })
      onSolicitado(data)
    } catch (e) {
      toast.error(interpretarError(e).detalle ?? 'No se pudo iniciar el trámite')
    }
  })

  if (!documentos.length && !movimientos.length && !recibos) return null

  return (
    <section aria-label="Acciones del predio seleccionado" className="grid min-w-0 gap-7 sm:gap-9">
      {documentos.length > 0 && (
        <section className="grid min-w-0 gap-3 sm:gap-4" aria-labelledby="documentos-predio">
          <h2 id="documentos-predio" className="text-sh1 text-primary">Documentos catastrales</h2>
          <div className={cuadricula}>
            {documentos.map((tipo) => (
              <TarjetaTramite key={tipo} tipo={tipo}>
                {/* #871, #1072: con un movimiento en curso el servidor no la emite; se dice desde el inicio, no al dar clic. */}
                {enCurso && (
                  <AvisoMovimientoEnCurso id={`en-curso-${tipo}`} folio={enCurso} tipo={tipoEnCurso} className="w-full"
                    para={tipo === 'cedula' ? 'la cédula catastral' : 'la constancia de no adeudo'} />
                )}
                <Button className={boton} variant={tipo === (elegido ?? 'cedula') ? 'default' : 'outline'}
                  onClick={() => pedir(tipo)} disabled={solicitar.isPending || !!enCurso}
                  aria-describedby={enCurso ? `en-curso-${tipo}` : undefined}>
                  {FICHAS_SERVICIOS[tipo].boton}
                </Button>
              </TarjetaTramite>
            ))}
          </div>
        </section>
      )}
      {recibos && (
        <section className="grid min-w-0 gap-3 sm:gap-4" aria-labelledby="predial-predio">
          <h2 id="predial-predio" className="text-sh1 text-primary">Impuesto predial</h2>
          <TarjetaTramite tipo="recibos">
            <Button asChild variant={elegido === 'recibos' ? 'default' : 'outline'} className={boton}>
              <Link to="/recibos" search={{ predio }}>Recibos del predial</Link>
            </Button>
          </TarjetaTramite>
        </section>
      )}
      {movimientos.length > 0 && (
        <section className="grid min-w-0 gap-3 sm:gap-4" aria-labelledby="movimientos-predio">
          <h2 id="movimientos-predio" className="text-sh1 text-primary">Movimientos del predio</h2>
          {!propio ? (
            <p className="rounded-xl border border-border bg-card p-5 text-b1 text-muted-foreground">
              Solo el dueño del predio puede pedir fusión, subdivisión o baja.
            </p>
          ) : movimientoAbierto ? (
            // #641: con un movimiento abierto el servidor rechaza otro.
            <AvisoMovimientoEnCurso folio={movimientoAbierto} tipo={tipoEnCurso} para="otro movimiento"
              className="rounded-xl border border-border bg-card p-5" />
          ) : (
            <div className={cn(cuadricula, 'xl:grid-cols-3')}>
              {movimientos.map((tipo) => (
                <TarjetaTramite key={tipo} tipo={tipo}>
                  <DialogoMovimiento tipo={tipo} predio={predio} predios={predios}
                    onSolicitado={onSolicitado} destacado={tipo === elegido} className={boton} />
                </TarjetaTramite>
              ))}
            </div>
          )}
        </section>
      )}
    </section>
  )
}

function TarjetaTramite({ tipo, children }: { tipo: keyof typeof ICONOS; children: ReactNode }) {
  const { titulo, descripcion } = FICHAS_SERVICIOS[tipo]
  const Icono = ICONOS[tipo]
  const horizontal = tipo === 'recibos'
  return (
    <article className={cn(
      'grid min-w-0 grid-rows-[1fr_auto] gap-4 rounded-2xl border border-border bg-card p-5 shadow-sm transition-shadow hover:shadow-md motion-reduce:transition-none sm:gap-5 sm:p-6 lg:px-7',
      horizontal && 'lg:grid-cols-[minmax(0,1fr)_auto] lg:grid-rows-1 lg:items-center lg:gap-8',
    )}>
      <div className="grid min-w-0 content-start gap-3 sm:gap-4">
        <div className="flex items-center gap-3">
          <span className="grid size-11 shrink-0 place-items-center rounded-xl bg-primary/10 text-primary">
            <Icono className="size-5" strokeWidth={1.75} aria-hidden />
          </span>
          <h3 className="min-w-0 text-lg leading-tight font-semibold wrap-anywhere">{titulo}</h3>
        </div>
        <p className="max-w-prose text-b1 leading-relaxed text-muted-foreground">{descripcion}</p>
      </div>
      <div className={cn(
        'flex min-w-0 flex-wrap items-center gap-x-4 gap-y-2 border-t border-border pt-4',
        horizontal && 'lg:border-t-0 lg:pt-0',
      )}>
        {children}
        <Link to="/servicios/$tipo" params={{ tipo }}
          className="inline-flex min-h-12 items-center gap-1 rounded-md text-sd font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">
          Ver requisitos<span className="sr-only"> de {titulo}</span><ArrowRight className="size-4" aria-hidden />
        </Link>
      </div>
    </article>
  )
}
