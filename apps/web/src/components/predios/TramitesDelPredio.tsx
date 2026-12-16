import { Link } from '@tanstack/react-router'
import { ArrowRight, FileCheck2, FileText, Layers, MapPinOff, PanelsTopLeft, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'
import { toast } from 'sonner'

import { AvisoMovimientoEnCurso } from '@/components/predios/AvisoMovimientoEnCurso'
import { AvisoSinTramites } from '@/components/predios/AvisoSinTramites'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useSolicitar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { useEnvioUnico } from '@/lib/envio'
import { FICHAS_SERVICIOS, tipoMovimiento, type TipoServicio } from '@/lib/fichas-servicios'
import { PERMISOS_MIS_TRAMITES, tieneAlgunPermiso } from '@/lib/roles'

const ICONOS = { cedula: FileText, no_adeudo: FileCheck2, recibos: ReceiptText, fusion: Layers, subdivision: PanelsTopLeft, baja: MapPinOff }
const grupo = 'grid min-w-0 gap-1 py-5 sm:py-6'
const filas = 'grid min-w-0 divide-y divide-border'
const boton = 'h-auto min-h-12 w-full px-4 text-center whitespace-normal'

/** Trámites y movimientos que se pueden iniciar sobre el predio elegido. */
export function TramitesDelPredio({
  predio: { uuid: predio, propio, movimiento_folio: enCurso, movimiento_tipo: tipoEnCurso, impedimento },
  permisos,
  onSolicitado,
  elegido,
}: {
  predio: MiPredioOutput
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
  // #1130: un movimiento ya elegido abre su pantalla sin pasar por aquí.
  const movimientos = puedeMover && !elegido ? tipoMovimiento.options : []
  const recibos = !elegido || elegido === 'recibos'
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

  // #1135: sin estar a nombre de la persona no hay trámites; un solo aviso en lugar de las opciones.
  if (impedimento) return (
    <section aria-label="Acciones del predio seleccionado" className="min-w-0 rounded-2xl border border-border bg-card p-4 sm:p-6 lg:px-7">
      <AvisoSinTramites impedimento={impedimento} folio={enCurso} />
    </section>
  )

  return (
    // #1059: una sola tarjeta; cada grupo, un título y sus trámites como filas separadas por líneas finas.
    <section aria-label="Acciones del predio seleccionado"
      className="grid min-w-0 divide-y divide-border rounded-2xl border border-border bg-card px-4 sm:px-6 lg:px-7">
      {documentos.length > 0 && (
        <section className={grupo} aria-labelledby="documentos-predio">
          <h2 id="documentos-predio" className="text-sh1 text-primary">Documentos catastrales</h2>
          <ul className={filas}>
            {documentos.map((tipo) => (
              <FilaTramite key={tipo} tipo={tipo}
                aviso={enCurso && (
                  // #871, #1072: con un movimiento en curso el servidor no la emite; se dice desde el inicio, no al dar clic.
                  <AvisoMovimientoEnCurso id={`en-curso-${tipo}`} folio={enCurso} tipo={tipoEnCurso}
                    para={tipo === 'cedula' ? 'la cédula catastral' : 'la constancia de no adeudo'} />
                )}>
                <Button className={boton} variant={tipo === (elegido ?? 'cedula') ? 'default' : 'outline'}
                  onClick={() => pedir(tipo)} disabled={solicitar.isPending || !!enCurso}
                  aria-describedby={enCurso ? `en-curso-${tipo}` : undefined}>
                  {FICHAS_SERVICIOS[tipo].boton}
                </Button>
              </FilaTramite>
            ))}
          </ul>
        </section>
      )}
      {recibos && (
        <section className={grupo} aria-labelledby="predial-predio">
          <h2 id="predial-predio" className="text-sh1 text-primary">Impuesto predial</h2>
          <ul className={filas}>
            <FilaTramite tipo="recibos">
              <Button asChild variant={elegido === 'recibos' ? 'default' : 'outline'} className={boton}>
                <Link to="/recibos" search={{ predio }}>Pagos del predial</Link>
              </Button>
            </FilaTramite>
          </ul>
        </section>
      )}
      {movimientos.length > 0 && (
        <section className={grupo} aria-labelledby="movimientos-predio">
          <h2 id="movimientos-predio" className="text-sh1 text-primary">Movimientos del predio</h2>
          {!propio ? (
            <p className="py-3 text-b1 text-muted-foreground">
              Solo el dueño del predio puede pedir fusión, subdivisión o baja.
            </p>
          ) : tipoEnCurso ? (
            // #641, #1135: con un movimiento o un cambio de propietario abierto el servidor rechaza otro.
            <AvisoMovimientoEnCurso folio={enCurso} tipo={tipoEnCurso} para="otro movimiento" className="py-3" />
          ) : (
            <ul className={filas}>
              {movimientos.map((tipo) => (
                <FilaTramite key={tipo} tipo={tipo}>
                  {/* RF-MOV-03/04/05: cada movimiento abre su propia pantalla, como el alta. */}
                  <Button asChild variant="outline" className={boton}>
                    <Link to="/mis-predios/movimiento" search={{ tipo, predio }}>{FICHAS_SERVICIOS[tipo].boton}</Link>
                  </Button>
                </FilaTramite>
              ))}
            </ul>
          )}
        </section>
      )}
    </section>
  )
}

/** Un trámite como fila: icono, título y descripción; a la derecha (abajo en teléfono), su acción y debajo, alineado a la derecha, «Ver requisitos». */
function FilaTramite({ tipo, aviso, children }: { tipo: keyof typeof ICONOS; aviso?: ReactNode; children: ReactNode }) {
  const { titulo, descripcion } = FICHAS_SERVICIOS[tipo]
  const Icono = ICONOS[tipo]
  return (
    <li className="grid min-w-0 gap-3 py-4 md:grid-cols-[minmax(0,1fr)_minmax(0,24rem)] md:items-center md:gap-8">
      <div className="flex min-w-0 items-start gap-3">
        <Icono className="mt-0.5 size-6 shrink-0 text-primary" strokeWidth={1.75} aria-hidden />
        <div className="grid min-w-0 gap-1">
          <h3 className="text-lg leading-tight font-semibold wrap-anywhere">{titulo}</h3>
          <p className="text-b1 leading-relaxed text-muted-foreground">{descripcion}</p>
          {aviso}
        </div>
      </div>
      <div className="grid min-w-0 gap-1 pl-9 md:pl-0">
        {children}
        <Link to="/servicios/$tipo" params={{ tipo }}
          className="inline-flex min-h-10 items-center justify-self-end gap-1 rounded-md text-sd font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">
          Ver requisitos<span className="sr-only"> de {titulo}</span><ArrowRight className="size-4" aria-hidden />
        </Link>
      </div>
    </li>
  )
}
