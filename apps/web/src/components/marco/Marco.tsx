import { useLocation } from '@tanstack/react-router'
import type { ReactNode } from 'react'

import { Encabezado } from './Encabezado'
import { PiePagina } from './PiePagina'

/** Marco institucional. Cada pantalla decide su ancho (Inicio usa franjas a todo lo ancho). */
export function Marco({ children }: { children: ReactNode }) {
  const pathname = useLocation({ select: (location) => location.pathname })
  return (
    <div className="flex min-h-dvh flex-col bg-app-surface font-sans text-foreground dark:bg-background">
      <a
        href="#contenido"
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:rounded-sm focus:bg-background focus:px-4 focus:py-2 focus:text-primary"
      >
        Saltar al contenido
      </a>
      <Encabezado />
      <main key={pathname} id="contenido" className="flex-1 motion-safe:animate-view-enter">
        {children}
      </main>
      <PiePagina />
    </div>
  )
}
