import { cn } from '@/lib/utils'

import { BotonAccesibilidad } from './BotonAccesibilidad'
import { BotonAyuda } from './BotonAyuda'

/** En el mapa se coloca junto a sus controles para dejar libre el panel inferior. */
export function ControlesAsistencia({
  mostrarAyuda = true,
  className = 'fixed right-4 bottom-4 z-20 sm:right-6 sm:bottom-6',
}: { className?: string; mostrarAyuda?: boolean }) {
  return (
    <>
      <div className="fixed bottom-4 left-4 z-20 sm:bottom-6 sm:left-6">
        <BotonAccesibilidad />
      </div>
      {mostrarAyuda && <div className={cn('flex items-end', className)}><BotonAyuda /></div>}
    </>
  )
}
