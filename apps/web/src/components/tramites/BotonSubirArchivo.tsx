import { Upload } from 'lucide-react'
import { useRef } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { z } from 'zod'

const archivoPermitido = z.file().max(15 * 1024 * 1024)

export function BotonSubirArchivo({ nombre, reemplazo, ocupado, onElegir }: {
  nombre: string
  reemplazo?: boolean
  ocupado: boolean
  onElegir: (archivo: File) => void
}) {
  const entrada = useRef<HTMLInputElement>(null)
  function alElegir(archivo?: File) {
    if (entrada.current) entrada.current.value = ''
    if (!archivo) return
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
        <Upload aria-hidden /> {ocupado ? 'Subiendo…' : reemplazo ? 'Subir de nuevo' : 'Subir'}
        <span className="sr-only"> {nombre}</span>
      </Button>
    </>
  )
}
