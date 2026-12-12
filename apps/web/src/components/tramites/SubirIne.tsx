import { Upload } from 'lucide-react'
import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { unirFotos } from '@/lib/unirFotos'

import { FotoIne } from './FotoIne'
import { useSubirArchivo } from './useSubirArchivo'

/** DIO-8: la INE del expediente de un trámite. */
export function SubirIne({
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
  return <DialogoIne nombre={nombre} reemplazo={reemplazo} etiqueta={etiqueta} ocupado={ocupado} subir={subir} />
}

/**
 * DIO-8: la INE se sube por los dos lados. Dos fotos, que se unen en una, o un PDF que ya los trae. `subir` responde
 * si se recibió; también lo usa «Mi identidad» (#679).
 */
export function DialogoIne({ nombre, reemplazo, etiqueta, ocupado, subir }: {
  nombre: string
  reemplazo?: boolean
  etiqueta?: string
  ocupado: boolean
  subir: (archivo: File) => Promise<boolean>
}) {
  const [abierto, setAbierto] = useState(false)
  const [frente, setFrente] = useState<File>()
  const [reverso, setReverso] = useState<File>()
  const [uniendo, setUniendo] = useState(false)
  const pdf = useRef<HTMLInputElement>(null)
  const trabajando = uniendo || ocupado

  function cambiar(abrir: boolean) {
    setAbierto(abrir)
    setFrente(undefined)
    setReverso(undefined)
  }

  async function enviar(archivo: File) {
    if (await subir(archivo)) cambiar(false)
  }

  async function unirYSubir() {
    if (!frente || !reverso) return
    setUniendo(true)
    try {
      await enviar(await unirFotos(frente, reverso))
    } catch {
      toast.error('No pudimos abrir una de las fotos. Elige un JPG o PNG.')
    } finally {
      setUniendo(false)
    }
  }

  function elegirPdf(archivo?: File) {
    if (pdf.current) pdf.current.value = ''
    if (!archivo) return
    if (archivo.size === 0) toast.error('El archivo está vacío; elige otro')
    else if (archivo.size > 15 * 1024 * 1024) toast.error('El archivo pasa de 15 MB')
    else void enviar(archivo)
  }

  return (
    <Dialog open={abierto} onOpenChange={cambiar}>
      <DialogTrigger asChild>
        <Button variant={reemplazo ? 'outline' : 'default'}>
          <Upload aria-hidden /> {etiqueta ?? (reemplazo ? 'Subir de nuevo' : 'Subir')}
          <span className="sr-only"> {nombre}</span>
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Sube los dos lados de tu INE</DialogTitle>
          <DialogDescription>Toma cada foto de cerca y con buena luz. En el reverso deben verse bien los códigos QR.</DialogDescription>
        </DialogHeader>
        <div className="grid gap-3 sm:grid-cols-2">
          <FotoIne lado="Frente" foto={frente} onElegir={setFrente} />
          <FotoIne lado="Reverso" foto={reverso} onElegir={setReverso} />
        </div>
        <input ref={pdf} type="file" accept=".pdf,application/pdf" className="sr-only" tabIndex={-1} aria-hidden onChange={(e) => elegirPdf(e.target.files?.[0])} />
        <DialogFooter>
          <Button type="button" variant="outline" disabled={trabajando} onClick={() => pdf.current?.click()}>
            Tengo un PDF con los dos lados
          </Button>
          <Button type="button" disabled={!frente || !reverso || trabajando} onClick={() => void unirYSubir()}>
            Subir INE
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
