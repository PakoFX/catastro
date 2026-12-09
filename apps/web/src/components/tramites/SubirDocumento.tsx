import { Upload } from 'lucide-react'
import { useRef } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useSubirDocumento } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

const MAX = 15 * 1024 * 1024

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
  const entrada = useRef<HTMLInputElement>(null)
  const subir = useSubirDocumento()

  async function alElegir(archivo?: File) {
    if (entrada.current) entrada.current.value = ''
    if (!archivo) return
    // El servidor revisa el contenido; esto solo ahorra el viaje.
    if (archivo.size > MAX) return toast.error('El archivo pasa de 15 MB')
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

  return (
    <>
      <input
        ref={entrada}
        type="file"
        accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png"
        className="sr-only"
        tabIndex={-1}
        aria-hidden
        onChange={(e) => alElegir(e.target.files?.[0])}
      />
      <Button variant={reemplazo ? 'outline' : 'default'} disabled={subir.isPending} onClick={() => entrada.current?.click()}>
        <Upload aria-hidden /> {subir.isPending ? 'Subiendo…' : reemplazo ? 'Subir de nuevo' : 'Subir'}
        <span className="sr-only"> {nombre}</span>
      </Button>
    </>
  )
}
