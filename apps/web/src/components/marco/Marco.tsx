import { useLocation } from '@tanstack/react-router'
import type { ReactNode } from 'react'

import { Encabezado } from './Encabezado'
import { PiePagina } from './PiePagina'
import { SaltarAlContenido } from './SaltarAlContenido'

/** Marco institucional. Cada pantalla decide su ancho (Inicio usa franjas a todo lo ancho). */
export function Marco({ children }: { children: ReactNode }) {
  const pathname = useLocation({ select: (location) => location.pathname })
  return (
    <div className="flex min-h-dvh flex-col bg-app-surface font-sans text-foreground dark:bg-background">
      <SaltarAlContenido />
      <Encabezado />
      <main key={pathname} id="contenido" className="flex-1 motion-safe:animate-view-enter">
        {children}
      </main>
      <PiePagina />
    </div>
  )
}
