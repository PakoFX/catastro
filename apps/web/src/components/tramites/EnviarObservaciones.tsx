import { useQueryClient } from '@tanstack/react-query'
import { Send } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError, textoError } from '@/lib/api/cliente'
import { getAvisosCasosQueryKey, useEnviarObservaciones } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/**
 * #1049 (RF-DOC-05): rechazar un documento ya no manda el trámite a «Con observaciones». Con todo revisado, el Gestor
 * manda aquí todas las observaciones juntas; hasta entonces puede seguir aprobando o rechazando los demás.
 */
export function EnviarObservaciones({ folio, corregir, onEnviado, onConflicto }: {
  folio: string
  /** Nombres de los documentos rechazados u obligatorios que faltan (`observacionesPorEnviar`). */
  corregir: string[]
  onEnviado: (t: DetalleTramiteOutput) => void
  /** Otro Gestor se adelantó o el trámite ya cambió (409): se vuelve a cargar. */
  onConflicto: () => Promise<unknown>
}) {
  const enviar = useEnviarObservaciones()
  const queryClient = useQueryClient()

  async function confirmar() {
    try {
      const r = await enviar.mutateAsync({ folio })
      onEnviado(r.data)
      toast.success('Observaciones enviadas al solicitante')
      void queryClient.invalidateQueries({ queryKey: getAvisosCasosQueryKey() })
    } catch (e) {
      if (interpretarError(e).status !== 409) throw e
      toast.error(textoError(e))
      await onConflicto()
    }
  }

  return (
    <section aria-labelledby="observaciones-titulo" className="flex flex-col gap-3 rounded-md bg-card p-4 inset-ring inset-ring-border sm:flex-row sm:items-center sm:justify-between">
      <div className="flex flex-col gap-1">
        <h2 id="observaciones-titulo" className="font-semibold">Revisaste todos los documentos</h2>
        <p className="text-sd">Falta corregir: {corregir.join(', ')}. Envía las observaciones para que el solicitante las corrija todas juntas.</p>
      </div>
      <DialogoMotivo
        disparador={
          <Button disabled={enviar.isPending} className="shrink-0">
            <Send aria-hidden /> Enviar observaciones
          </Button>
        }
        titulo="Enviar las observaciones al solicitante"
        descripcion={`El trámite pasa a «Con observaciones» y el solicitante recibe el aviso con lo que debe corregir: ${corregir.join(', ')}. Después ya no puedes cambiar la revisión.`}
        confirmar="Enviar observaciones"
        variante="default"
        accion={confirmar}
      />
    </section>
  )
}
