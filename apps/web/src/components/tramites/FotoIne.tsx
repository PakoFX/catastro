import { Camera } from 'lucide-react'
import { useEffect, useState } from 'react'

/** Un lado de la credencial: se elige la foto y se ve antes de subirla. El recuadro mide lo mismo con o sin foto. */
export function FotoIne({ lado, foto, onElegir }: { lado: 'Frente' | 'Reverso'; foto?: File; onElegir: (f: File) => void }) {
  const [vista, setVista] = useState<string>()
  useEffect(() => {
    if (!foto) return setVista(undefined)
    const url = URL.createObjectURL(foto)
    setVista(url)
    return () => URL.revokeObjectURL(url)
  }, [foto])

  return (
    <label className="flex cursor-pointer flex-col gap-2 rounded-md border p-3 text-sd focus-within:ring-2 focus-within:ring-ring">
      <span className="font-semibold">{lado}</span>
      <span className="flex h-32 items-center justify-center overflow-hidden rounded-md bg-muted">
        {vista ? <img src={vista} alt={`${lado} elegido`} className="size-full object-contain" /> : <Camera className="size-8 text-muted-foreground" aria-hidden />}
      </span>
      <span className="text-primary underline">{foto ? 'Cambiar foto' : 'Elegir foto'}</span>
      <input
        type="file"
        accept=".jpg,.jpeg,.png,image/jpeg,image/png"
        className="sr-only"
        onChange={(e) => {
          const f = e.target.files?.[0]
          e.target.value = ''
          if (f) onElegir(f)
        }}
      />
    </label>
  )
}
