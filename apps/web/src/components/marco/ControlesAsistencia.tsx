import { cn } from '@/lib/utils'

import { BotonAccesibilidad } from './BotonAccesibilidad'
import { BotonAyuda } from './BotonAyuda'

/**
 * #1075: Accesibilidad va justo arriba de Ayuda, en la misma esquina y más chico. En el mapa se coloca junto a sus
 * controles para dejar libre el panel inferior.
 */
export function ControlesAsistencia({
  mostrarAyuda = true,
  className = 'fixed right-4 bottom-4 z-20 sm:right-6 sm:bottom-6',
}: { className?: string; mostrarAyuda?: boolean }) {
  return (
    <div data-slot="asistencia" className={cn('flex flex-col items-end gap-2', className)}>
      <BotonAccesibilidad />
      {mostrarAyuda && <BotonAyuda />}
    </div>
  )
}
