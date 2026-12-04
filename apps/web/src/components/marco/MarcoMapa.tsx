import type { ReactNode } from 'react'

import { Encabezado } from './Encabezado'
import { SaltarAlContenido } from './SaltarAlContenido'

/**
 * Marco de las pantallas de mapa: ocupa justo el alto de la ventana y no lleva pie de página, para que el mapa
 * llene todo lo que queda bajo el encabezado y lo demás flote encima.
 */
export function MarcoMapa({ children }: { children: ReactNode }) {
  return (
    <div className="flex h-dvh flex-col bg-background font-sans text-foreground">
      <SaltarAlContenido />
      <Encabezado />
      <main id="contenido" className="relative min-h-0 flex-1 overflow-y-auto">
        {children}
      </main>
    </div>
  )
}
