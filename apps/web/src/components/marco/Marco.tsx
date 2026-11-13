import type { ReactNode } from 'react'

import { Encabezado } from './Encabezado'
import { PiePagina } from './PiePagina'

/** Marco institucional. Cada pantalla decide su ancho (Inicio usa franjas a todo lo ancho). */
export function Marco({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-dvh flex-col bg-background font-sans text-foreground">
      <a
        href="#contenido"
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:rounded-sm focus:bg-background focus:px-4 focus:py-2 focus:text-primary"
      >
        Saltar al contenido
      </a>
      <Encabezado />
      <main id="contenido" className="flex-1">
        {children}
      </main>
      <PiePagina />
    </div>
  )
}
