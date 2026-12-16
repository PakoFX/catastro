import { useQueryClient } from '@tanstack/react-query'
import { Check, X } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError, textoError } from '@/lib/api/cliente'
import { getAvisosCasosQueryKey, useRevisarDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { motivosDocumento } from '@/lib/motivos-sugeridos'

/** RF-DOC-06: la escritura de una cédula o constancia se aprueba cotejando el titular (la regla vive en el servidor). */
const pideCotejo = (tipo: string, clave: string) => clave === 'ESCRITURA' && (tipo === 'cedula' || tipo === 'no_adeudo')

/**
 * RF-DOC-05: ventanilla aprueba o rechaza (con motivo) un documento en revisión. Aprobar se confirma (#766), y lo ya
 * aprobado se puede rechazar con su motivo mientras el trámite siga en revisión.
 */
export function RevisarDocumento({
  folio,
  id,
  nombre,
  clave,
  aprobado = false,
  tramite,
  onRevisado,
  onConflicto,
}: {
  folio: string
  id: number
  nombre: string
  clave: string
  /** #766: ya aprobado; solo queda rechazarlo si fue un error. */
  aprobado?: boolean
  /** Tipo y titular, para el cotejo de la escritura; y quién lleva el caso (#684). */
  tramite: Pick<DetalleTramiteOutput, 'tipo' | 'titular' | 'asignado' | 'mio'>
  onRevisado: (t: DetalleTramiteOutput) => void
  /** #682: otro Gestor se adelantó (409); hay que volver a cargar el trámite. */
  onConflicto: () => Promise<unknown>
}) {
  const revisar = useRevisarDocumento()
  const queryClient = useQueryClient()
  const enviar = async (aprobar: boolean, motivo?: string, titularDocumento?: string) => {
    const r = await revisar.mutateAsync({ folio, id, data: { aprobar, motivo, titular_documento: titularDocumento } })
    onRevisado(r.data)
    void queryClient.invalidateQueries({ queryKey: getAvisosCasosQueryKey() })
    if (aprobar) toast.success(`${nombre}: aprobado`)
    // #684: revisar un documento de un caso libre te lo asigna; que se sepa.
    if (!tramite.asignado && !tramite.mio && r.data.mio) toast.info('El caso estaba libre: ahora lo llevas tú')
  }
  /** Con un 409 otro ya lo decidió: se dice y se vuelve a cargar, en vez de dejar el diálogo abierto sobre algo viejo. */
  const conflicto = async (e: unknown) => {
    if (interpretarError(e).status !== 409) throw e
    toast.error(textoError(e))
    await onConflicto()
  }

  return (
    <>
      {aprobado ? null : pideCotejo(tramite.tipo, clave) ? (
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
          accion={(titular) => enviar(true, undefined, titular).catch(conflicto)}
        />
      ) : (
        <DialogoMotivo
          disparador={
            <Button variant="outline" disabled={revisar.isPending}>
              <Check aria-hidden /> Aprobar<span className="sr-only"> {nombre}</span>
            </Button>
          }
          titulo={`¿Aprobar «${nombre}»?`}
          descripcion="El solicitante verá que ya está aprobado. Si te equivocas, puedes rechazarlo con su motivo mientras el trámite siga en revisión."
          confirmar="Aprobar"
          variante="default"
          accion={() => enviar(true).catch(conflicto)}
        />
      )}
      <DialogoMotivo
        disparador={
          <Button variant="outline" className="text-destructive">
            <X aria-hidden /> Rechazar<span className="sr-only"> {nombre}</span>
          </Button>
        }
        titulo={`Rechazar ${nombre}`}
        descripcion={`${aprobado ? 'Ya estaba aprobado. ' : ''}El solicitante verá este motivo y tendrá que subirlo de nuevo.`}
        cuando="El trámite sigue abierto: dile qué está mal y qué debe subir."
        sugerencias={motivosDocumento(clave)}
        confirmar="Rechazar"
        minimo={5}
        accion={(motivo) => enviar(false, motivo).catch(conflicto)}
      />
    </>
  )
}
