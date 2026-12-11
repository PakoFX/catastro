import { Check, X } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useRevisarDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** RF-DOC-06: la escritura de una cédula o constancia se aprueba cotejando el titular (la regla vive en el servidor). */
const pideCotejo = (tipo: string, clave: string) => clave === 'ESCRITURA' && (tipo === 'cedula' || tipo === 'no_adeudo')

/** RF-DOC-05: ventanilla aprueba o rechaza (con motivo) un documento en revisión. */
export function RevisarDocumento({
  folio,
  id,
  nombre,
  clave,
  tramite,
  onRevisado,
}: {
  folio: string
  id: number
  nombre: string
  clave: string
  /** Tipo y titular del trámite, para el cotejo de la escritura. */
  tramite: { tipo: string; titular: string }
  onRevisado: (t: DetalleTramiteOutput) => void
}) {
  const revisar = useRevisarDocumento()
  const enviar = async (aprobar: boolean, motivo?: string, titularDocumento?: string) => {
    const r = await revisar.mutateAsync({ folio, id, data: { aprobar, motivo, titular_documento: titularDocumento } })
    onRevisado(r.data)
  }

  return (
    <>
      {pideCotejo(tramite.tipo, clave) ? (
        <DialogoMotivo
          disparador={
            <Button variant="outline" disabled={revisar.isPending}>
              <Check aria-hidden /> Aprobar<span className="sr-only"> {nombre}</span>
            </Button>
          }
          titulo={`Cotejar ${nombre}`}
          descripcion={`Escribe el nombre del titular tal como aparece en el documento. Debe coincidir con el titular del trámite: ${tramite.titular}.`}
          etiqueta="Titular en la escritura"
          campo="titular_documento"
          confirmar="Cotejar y aprobar"
          variante="default"
          minimo={3}
          accion={(titular) => enviar(true, undefined, titular).then(() => toast.success(`${nombre}: aprobado`))}
        />
      ) : (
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
      )}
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
