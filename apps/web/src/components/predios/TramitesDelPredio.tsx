import { Link } from '@tanstack/react-router'
import { toast } from 'sonner'

import { DialogoMovimiento } from '@/components/predios/DialogoMovimiento'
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
}: {
  predio: string
  predios: MiPredioOutput[]
  permisos: string[]
  onSolicitado: (t: DetalleTramiteOutput) => void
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
      <Button onClick={() => pedir('cedula')} disabled={solicitar.isPending}>
        Solicitar cédula catastral
      </Button>
      <Button variant="outline" onClick={() => pedir('no_adeudo')} disabled={solicitar.isPending}>
        Constancia de no adeudo
      </Button>
      <Button asChild variant="outline">
        <Link to="/recibos" search={{ predio, pagina: 1 }}>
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
