import { Trash2 } from 'lucide-react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useQuitarDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** #635: antes de enviar el expediente, el solicitante quita un documento que subió por error. */
export function QuitarDocumento({
  folio,
  id,
  nombre,
  onQuitado,
}: {
  folio: string
  id: number
  nombre: string
  onQuitado: (t: DetalleTramiteOutput) => Promise<void>
}) {
  const quitar = useQuitarDocumento()

  async function alQuitar() {
    try {
      const r = await quitar.mutateAsync({ folio, id })
      await onQuitado(r.data)
      toast.success(`Quitaste ${nombre}`)
    } catch (e) {
      const error = interpretarError(e)
      toast.error(error.detalle ?? error.message)
    }
  }

  return (
    <Button variant="ghost" disabled={quitar.isPending} onClick={() => void alQuitar()}>
      <Trash2 aria-hidden /> {quitar.isPending ? 'Quitando…' : 'Quitar'}
      <span className="sr-only"> {nombre}</span>
    </Button>
  )
}
