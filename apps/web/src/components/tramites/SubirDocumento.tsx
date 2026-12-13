import { SelectorArchivo } from './SelectorArchivo'
import { useSubirArchivo } from './useSubirArchivo'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** Botón que abre el selector de archivo y sube el documento (PDF, JPG o PNG hasta 15 MB). */
export function SubirDocumento({
  folio,
  clave,
  nombre,
  reemplazo,
  etiqueta,
  onSubido,
}: {
  folio: string
  clave: string
  nombre: string
  reemplazo?: boolean
  etiqueta?: string
  onSubido: (t: DetalleTramiteOutput) => void
}) {
  const { subir, ocupado } = useSubirArchivo({ folio, clave, nombre, onSubido })
  return <SelectorArchivo nombre={nombre} reemplazo={reemplazo} etiqueta={etiqueta} ocupado={ocupado} onElegir={(archivo) => void subir(archivo)} />
}
