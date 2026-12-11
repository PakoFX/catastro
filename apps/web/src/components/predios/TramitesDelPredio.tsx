import { Link } from '@tanstack/react-router'
import { toast } from 'sonner'

import { DialogoMovimiento } from '@/components/predios/DialogoMovimiento'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useSolicitar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { useEnvioUnico } from '@/lib/envio'
import { FICHAS_SERVICIOS, type TipoServicio } from '@/lib/fichas-servicios'
import { PERMISOS_MIS_TRAMITES, tieneAlgunPermiso } from '@/lib/roles'

/** Trámites y movimientos que se pueden iniciar sobre el predio elegido. */
export function TramitesDelPredio({
  predio,
  predios,
  permisos,
  onSolicitado,
  elegido,
}: {
  predio: string
  predios: MiPredioOutput[]
  permisos: string[]
  onSolicitado: (t: DetalleTramiteOutput) => void
  elegido?: TipoServicio
}) {
  const solicitar = useSolicitar()
  const puedeMover = permisos.includes('tramite:solicitar:propios')
  // EVE-1: solo el dueño vigente mueve el predio; quien lo sigue o lo tiene por instrumento solo pide documentos.
  const { propio = false, movimiento_folio: enCurso } = predios.find((p) => p.uuid === predio) ?? {}
  const documentos = tieneAlgunPermiso({ permisos }, PERMISOS_MIS_TRAMITES)
    ? (['cedula', 'no_adeudo'] as const).filter((tipo) => !elegido || elegido === tipo)
    : []
  const movimientos = puedeMover ? (['fusion', 'subdivision', 'baja'] as const).filter((tipo) => !elegido || elegido === tipo) : []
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

  return (
    <section aria-label="Acciones del predio seleccionado" className="grid gap-4">
      {documentos.length > 0 && <div className="grid gap-2 border-t pt-3 [&>button]:justify-start">
        {!elegido && <h3 className="text-sm font-semibold">Documentos catastrales</h3>}
        {documentos.map((tipo) => (
          <Button key={tipo} variant={tipo === (elegido ?? 'cedula') ? 'default' : 'outline'} onClick={() => pedir(tipo)} disabled={solicitar.isPending}>
            {FICHAS_SERVICIOS[tipo].boton}
          </Button>
        ))}
      </div>}
      {recibos && <div className="grid gap-2 border-t pt-3">
        {!elegido && <h3 className="text-sm font-semibold">Impuesto predial</h3>}
        <Button asChild variant={elegido === 'recibos' ? 'default' : 'outline'} className="justify-start">
          <Link to="/recibos" search={{ predio }}>Recibos del predial</Link>
        </Button>
      </div>}
      {propio && movimientos.length > 0 && (
        <div className="grid gap-2 border-t pt-3 [&>button]:justify-start">
          {!elegido && <h3 className="text-sm font-semibold">Movimientos del predio</h3>}
          {/* #641: con un movimiento abierto el servidor rechaza otro. */}
          {enCurso ? (
            <p className="text-sd text-muted-foreground">
              Ya hay un movimiento en curso:{' '}
              <Link to="/mis-tramites/$folio" params={{ folio: enCurso }} className="font-semibold text-primary underline underline-offset-4">{enCurso}</Link>.
            </p>
          ) : movimientos.map((tipo) => (
            <DialogoMovimiento key={tipo} tipo={tipo} predio={predio} predios={predios} onSolicitado={onSolicitado} destacado={tipo === elegido} />
          ))}
        </div>
      )}
      {!propio && movimientos.length > 0 && (
        <p className="border-t pt-3 text-sd text-muted-foreground">Solo el dueño del predio puede pedir fusión, subdivisión o baja.</p>
      )}
    </section>
  )
}
