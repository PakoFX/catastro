import { Send } from 'lucide-react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'
import { interpretarError } from '@/lib/api/cliente'
import { useEnviarARevision } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/**
 * DIO-11 (RF-DOC-01): el solicitante manda su expediente a revisión. La acción está mientras el trámite sigue en
 * «recibido» o, para mandar lo corregido, en «observaciones» (#993), y el botón se activa con lo obligatorio completo (y la constancia aceptada).
 */
export function EnviarARevision({
  folio,
  completo,
  porAceptar,
  corrige,
  faltanOpcionales,
  onEnviado,
}: {
  folio: string
  /** Lo obligatorio está entregado (`expedienteCompleto`). */
  completo: boolean
  /** RF-TRA-12: la constancia todavía no se acepta con su código. */
  porAceptar: boolean
  /** #993: el trámite está en observaciones y lo que se manda son las correcciones. */
  corrige: boolean
  /** Hay opcionales sin subir: después de enviarlo ya no se puede. */
  faltanOpcionales: boolean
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

  // #857: listo para enviar, el bloque se destaca; quien no veía el botón creía que ya había terminado.
  const listo = completo && !porAceptar
  return (
    <div className={cn('mt-4 flex flex-col gap-2 rounded-md p-4', listo ? 'bg-primary/10 inset-ring-2 inset-ring-primary' : 'inset-ring inset-ring-border')}>
      <p className={cn('text-sd', listo ? 'font-semibold text-foreground' : 'text-muted-foreground')}>
        {!completo
          ? corrige ? 'Corrige los documentos que se indican para poder enviarlos.' : 'Sube los documentos obligatorios para poder enviarlo.'
          : porAceptar
            ? 'Ya está lo obligatorio. Acepta tu solicitud con el código de tu correo para poder enviarla.'
            : `${corrige ? 'Ya están tus correcciones, pero falta enviarlas: hasta que pulses «Enviar a revisión», nadie las revisa.' : 'Ya está lo obligatorio, pero falta enviarlo: hasta que pulses «Enviar a revisión», nadie lo revisa.'}${faltanOpcionales ? ' Si necesitas un opcional, súbelo antes: después ya no se puede.' : ''}`}
      </p>
      <Button className="w-full sm:w-auto sm:self-end" disabled={!completo || porAceptar || enviar.isPending} onClick={() => void alEnviar()}>
        <Send aria-hidden /> {enviar.isPending ? 'Enviando…' : 'Enviar a revisión'}
      </Button>
    </div>
  )
}
