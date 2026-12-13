import { Check, Copy, Download } from 'lucide-react'
import { useId, useState } from 'react'

import { Button } from '@/components/ui/button'

/** RF-CTA-15 (#889): con estos o menos sin usar, se pide generar otros. Igual que `CodigosRecuperacion.Pocos` en la API. */
export const POCOS_CODIGOS = 2

/** Archivo de texto con los códigos, para guardarlos fuera del navegador. */
function descargar(codigos: string[]) {
  const texto = [
    'Códigos de recuperación · Catastro Municipal de Coatzacoalcos',
    'Cada uno sirve una sola vez para entrar si pierdes tu app autenticadora.',
    '',
    ...codigos,
    '',
  ].join('\n')
  const enlace = document.createElement('a')
  enlace.href = URL.createObjectURL(new Blob([texto], { type: 'text/plain;charset=utf-8' }))
  enlace.download = 'codigos-recuperacion-catastro.txt'
  enlace.click()
  URL.revokeObjectURL(enlace.href)
}

/**
 * RF-CTA-15 (#889): los diez códigos de recuperación, que solo se muestran esta vez. Para seguir hay que marcar que ya
 * se guardaron; se pueden copiar o descargar en un .txt.
 */
export function CodigosRecuperacion({ codigos, onContinuar }: { codigos: string[]; onContinuar: () => void }) {
  const [guardados, setGuardados] = useState(false)
  const [copiados, setCopiados] = useState(false)
  const casilla = useId()

  async function copiar() {
    try {
      await navigator.clipboard.writeText(codigos.join('\n'))
      setCopiados(true)
    } catch {
      setCopiados(false)
    }
  }

  return (
    <section aria-labelledby={`${casilla}-titulo`} className="flex flex-col gap-4">
      <div className="flex flex-col gap-1">
        <h2 id={`${casilla}-titulo`} className="text-sh1 font-semibold">Guarda tus códigos de recuperación</h2>
        <p className="text-sd text-muted-foreground">
          Si pierdes tu app autenticadora, entra con uno de estos códigos. Cada uno sirve una sola vez y no los volveremos a mostrar.
        </p>
      </div>
      <ol aria-label="Códigos de recuperación" className="grid grid-cols-2 gap-2 rounded-lg bg-secondary p-4 font-mono text-sh1 text-secondary-foreground">
        {codigos.map((codigo) => (
          <li key={codigo} className="text-center tracking-wider">{codigo}</li>
        ))}
      </ol>
      <div className="grid grid-cols-2 gap-2">
        <Button type="button" variant="outline" onClick={copiar}>
          {copiados ? <Check aria-hidden /> : <Copy aria-hidden />} {copiados ? 'Copiados' : 'Copiar'}
        </Button>
        <Button type="button" variant="outline" onClick={() => descargar(codigos)}>
          <Download aria-hidden /> Descargar .txt
        </Button>
      </div>
      <label htmlFor={casilla} className="flex items-center gap-2 text-sd">
        <input id={casilla} type="checkbox" checked={guardados} onChange={(e) => setGuardados(e.target.checked)} className="size-5 accent-primary" />
        Ya los guardé en un lugar seguro
      </label>
      <Button type="button" className="w-full" disabled={!guardados} onClick={onContinuar}>
        Continuar
      </Button>
    </section>
  )
}
