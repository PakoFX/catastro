import { Send } from 'lucide-react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useEnviarARevision } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/**
 * DIO-11 (RF-DOC-01): el solicitante manda su expediente a revisión. La acción está mientras el trámite sigue en
 * «recibido» y el botón se activa con lo obligatorio completo (y la constancia aceptada).
 */
export function EnviarARevision({
  folio,
  completo,
  porAceptar,
  onEnviado,
}: {
  folio: string
  /** Lo obligatorio está entregado (`expedienteCompleto`). */
  completo: boolean
  /** RF-TRA-12: la constancia todavía no se acepta con su código. */
  porAceptar: boolean
  onEnviado: (t: DetalleTramiteOutput) => Promise<void>
}) {
  const enviar = useEnviarARevision()

  async function alEnviar() {
    try {
      const r = await enviar.mutateAsync({ folio })
      await onEnviado(r.data)
      toast.success(`Trámite ${folio} enviado a revisión`)
    } catch (e) {
      const error = interpretarError(e)
      toast.error(error.detalle ?? error.message)
    }
  }

  return (
    <div className="flex flex-col gap-2 border-t border-border pt-4">
      <p className="text-sd text-muted-foreground">
        {!completo
          ? 'Sube los documentos obligatorios para poder enviarlo.'
          : porAceptar
            ? 'Ya está lo obligatorio. Acepta tu solicitud con el código de tu correo para poder enviarla.'
            : 'Ya está lo obligatorio. Si necesitas un opcional, como la carta poder, súbelo antes: después ya no se puede.'}
      </p>
      <Button className="w-full sm:w-auto sm:self-end" disabled={!completo || porAceptar || enviar.isPending} onClick={() => void alEnviar()}>
        <Send aria-hidden /> {enviar.isPending ? 'Enviando…' : 'Enviar a revisión'}
      </Button>
    </div>
  )
}
