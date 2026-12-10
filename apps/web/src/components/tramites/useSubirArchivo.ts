import { toast } from 'sonner'

import { interpretarError } from '@/lib/api/cliente'
import { useSubirDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** Sube un archivo del expediente y avisa cómo le fue. `subir` responde si se recibió. */
export function useSubirArchivo({ folio, clave, nombre, onSubido }: { folio: string; clave: string; nombre: string; onSubido: (t: DetalleTramiteOutput) => void }) {
  const peticion = useSubirDocumento()

  async function subir(archivo: File) {
    try {
      const r = await peticion.mutateAsync({ folio, data: { tipo: clave, archivo } })
      toast.success(`${nombre}: recibido`)
      onSubido(r.data)
      return true
    } catch (e) {
      // DIO-10: el título es genérico («Hay datos por corregir»); el motivo viene en `campos` (422) o en el detalle (409).
      const error = interpretarError(e)
      toast.error(error.campos.archivo ?? Object.values(error.campos)[0] ?? error.detalle ?? error.message)
      return false
    }
  }

  return { subir, ocupado: peticion.isPending }
}
