import { Upload } from 'lucide-react'
import { useRef } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'

import { Button } from '@/components/ui/button'

const archivoPermitido = z.file().max(15 * 1024 * 1024)

export function SelectorArchivo({ nombre, reemplazo, etiqueta, ocupado, onElegir }: {
  nombre: string
  reemplazo?: boolean
  etiqueta?: string
  ocupado: boolean
  onElegir: (archivo: File) => void
}) {
  const entrada = useRef<HTMLInputElement>(null)

  function alElegir(archivo?: File) {
    if (entrada.current) entrada.current.value = ''
    if (!archivo) return
    // #636: vacío no es «de otro formato»; se avisa antes de subirlo.
    if (archivo.size === 0) {
      toast.error('El archivo está vacío; elige otro')
      return
    }
    const resultado = archivoPermitido.safeParse(archivo)
    if (!resultado.success) {
      toast.error('El archivo pasa de 15 MB')
      return
    }
    onElegir(resultado.data)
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
      <Button variant={reemplazo ? 'outline' : 'default'} disabled={ocupado} onClick={() => entrada.current?.click()}>
        <Upload aria-hidden /> {ocupado ? 'Subiendo…' : etiqueta ?? (reemplazo ? 'Subir de nuevo' : 'Subir')}
        <span className="sr-only"> {nombre}</span>
      </Button>
    </>
  )
}
