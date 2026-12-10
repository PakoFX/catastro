import { toast } from 'sonner'

import { BotonSubirArchivo } from './BotonSubirArchivo'
import { interpretarError } from '@/lib/api/cliente'
import { useSubirDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** Botón que abre el selector de archivo y sube el documento (PDF, JPG o PNG hasta 15 MB). */
export function SubirDocumento({
  folio,
  clave,
  nombre,
  reemplazo,
  onSubido,
}: {
  folio: string
  clave: string
  nombre: string
  reemplazo?: boolean
  onSubido: (t: DetalleTramiteOutput) => void
}) {
  const subir = useSubirDocumento()

  async function alElegir(archivo: File) {
    try {
      const r = await subir.mutateAsync({ folio, data: { tipo: clave, archivo } })
      toast.success(`${nombre}: recibido`)
      onSubido(r.data)
    } catch (e) {
      // DIO-10: el título es genérico («Hay datos por corregir»); el motivo viene en `campos` (422) o en el detalle (409).
      const error = interpretarError(e)
      toast.error(error.campos.archivo ?? Object.values(error.campos)[0] ?? error.detalle ?? error.message)
    }
  }

  return <BotonSubirArchivo nombre={nombre} reemplazo={reemplazo} ocupado={subir.isPending} onElegir={(archivo) => void alElegir(archivo)} />
}
