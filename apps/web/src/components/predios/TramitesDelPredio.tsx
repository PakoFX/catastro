import { Link } from '@tanstack/react-router'
import { toast } from 'sonner'

import { DialogoMovimiento } from '@/components/predios/DialogoMovimiento'
import { TRAMITES_ELEGIBLES, type TramiteElegible } from '@/components/predios/AvisoTramiteElegido'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useSolicitar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'

/** Trámites y movimientos que se pueden iniciar sobre el predio elegido. */
export function TramitesDelPredio({
  predio,
  predios,
  permisos,
  onSolicitado,
  elegido = 'cedula',
}: {
  predio: string
  predios: MiPredioOutput[]
  permisos: string[]
  onSolicitado: (t: DetalleTramiteOutput) => void
  /** El trámite elegido en la portada va como botón principal; el otro, secundario. Mismo orden y tamaño: nada se mueve. */
  elegido?: TramiteElegible
}) {
  const solicitar = useSolicitar()
  const puedeAlta = permisos.includes('tramite:solicitar:propios')

  async function pedir(tipo: 'cedula' | 'no_adeudo') {
    try {
      const { data } = await solicitar.mutateAsync({ data: { tipo, predio } })
      onSolicitado(data)
    } catch (e) {
      toast.error(interpretarError(e).detalle ?? 'No se pudo iniciar el trámite')
    }
  }

  return (
    <>
      {(['cedula', 'no_adeudo'] as const).map((tipo) => (
        <Button key={tipo} variant={tipo === elegido ? 'default' : 'outline'} onClick={() => pedir(tipo)} disabled={solicitar.isPending}>
          {TRAMITES_ELEGIBLES[tipo].boton}
        </Button>
      ))}
      <Button asChild variant="outline">
        <Link to="/recibos" search={{ predio }}>
          Recibos del predial
        </Link>
      </Button>
      {puedeAlta &&
        (['fusion', 'subdivision', 'baja'] as const).map((tipo) => (
          <DialogoMovimiento key={tipo} tipo={tipo} predio={predio} predios={predios} onSolicitado={onSolicitado} />
        ))}
    </>
  )
}
