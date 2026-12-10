import { Link } from '@tanstack/react-router'
import { AArrowDown, AArrowUp, ALargeSmall, Moon, PersonStanding, Sun, type LucideIcon } from 'lucide-react'
import { useEffect, useState, type ComponentProps } from 'react'

import { aplicarPreferencias, leerPreferencias, type Preferencias } from '@/lib/preferencias'
import { cn } from '@/lib/utils'

import { contenedor } from './contenedor'

const NIVELES = ['normal', 'grande', 'muy-grande'] as const
const boton = 'flex size-8 items-center justify-center rounded-md text-brand-wine transition-colors hover:bg-app-surface focus-visible:outline-2 focus-visible:outline-brand-wine disabled:opacity-40 dark:text-foreground dark:hover:bg-secondary dark:focus-visible:outline-ring'

export function BarraAccesibilidad() {
  const [p, setP] = useState(leerPreferencias)
  useEffect(() => aplicarPreferencias(p), [p])
  const cambiar = (cambio: Partial<Preferencias>) => setP((actual) => ({ ...actual, ...cambio }))
  const nivel = NIVELES.indexOf(p.texto)

  return (
    <div className="border-b border-border bg-card dark:bg-background">
      <div className={cn(contenedor, 'flex items-center justify-end gap-1 py-1')}>
        <div role="group" aria-label="Tamaño del texto" className="flex items-center gap-1">
          <Icono icono={AArrowDown} etiqueta="Reducir texto" disabled={nivel === 0} onClick={() => cambiar({ texto: NIVELES[nivel - 1] })} />
          <Icono icono={ALargeSmall} etiqueta="Texto normal" disabled={nivel === 0} onClick={() => cambiar({ texto: 'normal' })} />
          <Icono icono={AArrowUp} etiqueta="Agrandar texto" disabled={nivel === NIVELES.length - 1} onClick={() => cambiar({ texto: NIVELES[nivel + 1] })} />
        </div>
        <span className="mx-1 h-5 w-px bg-border" aria-hidden />
        {/* KAT-15: interruptor con nombre fijo; el estado lo dice aria-pressed. */}
        <Icono icono={p.tema === 'oscuro' ? Sun : Moon} etiqueta="Tema oscuro" aria-pressed={p.tema === 'oscuro'} onClick={() => cambiar({ tema: p.tema === 'oscuro' ? 'claro' : 'oscuro' })} />
        <Link to="/accesibilidad" className={boton} aria-label="Declaración de accesibilidad" title="Declaración de accesibilidad"><PersonStanding className="size-5" aria-hidden /></Link>
      </div>
    </div>
  )
}

function Icono({ icono: Svg, etiqueta, ...props }: { icono: LucideIcon; etiqueta: string } & ComponentProps<'button'>) {
  return <button type="button" className={boton} aria-label={etiqueta} title={etiqueta} {...props}><Svg className="size-5" aria-hidden /></button>
}
