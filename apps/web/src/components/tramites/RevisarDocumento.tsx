import { Check, X } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useRevisarDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** RF-DOC-05: ventanilla aprueba o rechaza (con motivo) un documento en revisión. */
export function RevisarDocumento({
  folio,
  id,
  nombre,
  onRevisado,
}: {
  folio: string
  id: number
  nombre: string
  onRevisado: (t: DetalleTramiteOutput) => void
}) {
  const revisar = useRevisarDocumento()
  const enviar = async (aprobar: boolean, motivo?: string) => {
    const r = await revisar.mutateAsync({ folio, id, data: { aprobar, motivo } })
    onRevisado(r.data)
  }

  return (
    <>
      <Button
        variant="outline"
        disabled={revisar.isPending}
        onClick={() =>
          enviar(true).then(
            () => toast.success(`${nombre}: aprobado`),
            (e) => toast.error(interpretarError(e).message),
          )
        }
      >
        <Check aria-hidden /> Aprobar<span className="sr-only"> {nombre}</span>
      </Button>
      <DialogoMotivo
        disparador={
          <Button variant="outline" className="text-destructive">
            <X aria-hidden /> Rechazar<span className="sr-only"> {nombre}</span>
          </Button>
        }
        titulo={`Rechazar ${nombre}`}
        descripcion="El solicitante verá este motivo y tendrá que subirlo de nuevo."
        confirmar="Rechazar"
        minimo={5}
        accion={(motivo) => enviar(false, motivo)}
      />
    </>
  )
}
