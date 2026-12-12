import { useQueryClient } from '@tanstack/react-query'
import { Undo2 } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError, textoError } from '@/lib/api/cliente'
import { getAvisosCasosQueryKey, getRevisionesDocumentosQueryKey, useDeshacerRechazoDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/**
 * #859 (RF-DOC-05): el Gestor deshace un rechazo hecho por error mientras el trámite siga en revisión y el solicitante
 * no haya subido otro archivo; el documento vuelve a «En revisión» para aprobarlo o rechazarlo otra vez.
 */
export function DeshacerRechazo({ folio, id, nombre, onDeshecho, onConflicto }: {
  folio: string
  id: number
  nombre: string
  onDeshecho: (t: DetalleTramiteOutput) => void
  /** Otro Gestor se adelantó o el trámite ya cambió (409): se vuelve a cargar. */
  onConflicto: () => Promise<unknown>
}) {
  const deshacer = useDeshacerRechazoDocumento()
  const queryClient = useQueryClient()

  async function confirmar() {
    try {
      const r = await deshacer.mutateAsync({ folio, id })
      onDeshecho(r.data)
      toast.success(`${nombre}: vuelve a revisión`)
      void queryClient.invalidateQueries({ queryKey: getAvisosCasosQueryKey() })
      void queryClient.invalidateQueries({ queryKey: getRevisionesDocumentosQueryKey(folio) })
    } catch (e) {
      if (interpretarError(e).status !== 409) throw e
      toast.error(textoError(e))
      await onConflicto()
    }
  }

  return (
    <DialogoMotivo
      disparador={
        <Button variant="outline" disabled={deshacer.isPending}>
          <Undo2 aria-hidden /> Deshacer rechazo<span className="sr-only"> de {nombre}</span>
        </Button>
      }
      titulo={`Deshacer el rechazo de ${nombre}`}
      descripcion="El documento vuelve a «En revisión» para que lo apruebes o lo rechaces otra vez. Queda registrado en el historial de revisiones."
      confirmar="Deshacer rechazo"
      variante="default"
      accion={confirmar}
    />
  )
}
