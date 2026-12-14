import type { ReactNode } from 'react'

import { ControlesAsistencia } from './ControlesAsistencia'
import { Encabezado } from './Encabezado'
import { PiePagina } from './PiePagina'
import { SaltarAlContenido } from './SaltarAlContenido'

/** Marco institucional. Cada pantalla decide su ancho (Inicio usa franjas a todo lo ancho). */
export function Marco({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-dvh flex-col bg-app-surface font-sans text-foreground dark:bg-background">
      <SaltarAlContenido />
      <Encabezado />
      <main id="contenido" className="flex-1">
        {children}
      </main>
      <PiePagina />
      <ControlesAsistencia />
    </div>
  )
}
