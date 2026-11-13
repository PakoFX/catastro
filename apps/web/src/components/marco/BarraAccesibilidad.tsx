import { Link } from '@tanstack/react-router'
import { AArrowDown, AArrowUp, ALargeSmall, Moon, PersonStanding, Sun, type LucideIcon } from 'lucide-react'
import { useEffect, useState, type ComponentProps } from 'react'

import { aplicarPreferencias, leerPreferencias, type Preferencias } from '@/lib/preferencias'

const NIVELES = ['normal', 'grande', 'muy-grande'] as const
const boton =
  'flex size-8 items-center justify-center rounded-sm hover:bg-white/10 focus-visible:outline-2 focus-visible:outline-table-header-foreground disabled:opacity-40 disabled:hover:bg-transparent'

/** Tamaño de texto y tema claro/oscuro (WCAG 1.4.4 y 1.4.3), solo íconos con etiqueta accesible. */
export function BarraAccesibilidad() {
  const [p, setP] = useState(leerPreferencias)
  useEffect(() => aplicarPreferencias(p), [p])
  const cambiar = (cambio: Partial<Preferencias>) => setP((actual) => ({ ...actual, ...cambio }))
  const nivel = NIVELES.indexOf(p.texto)

  return (
    <div className="border-b border-table-header-foreground/20 bg-table-header text-table-header-foreground">
      <div className="mx-auto flex max-w-7xl items-center justify-end gap-1 px-4 py-0.5 sm:px-6">
        <div role="group" aria-label="Tamaño del texto" className="flex items-center gap-1">
          <Icono icono={AArrowDown} etiqueta="Reducir texto" disabled={nivel === 0} onClick={() => cambiar({ texto: NIVELES[nivel - 1] })} />
          <Icono icono={ALargeSmall} etiqueta="Texto normal" disabled={nivel === 0} onClick={() => cambiar({ texto: 'normal' })} />
          <Icono icono={AArrowUp} etiqueta="Agrandar texto" disabled={nivel === NIVELES.length - 1} onClick={() => cambiar({ texto: NIVELES[nivel + 1] })} />
        </div>
        <span className="mx-1 h-5 w-px bg-table-header-foreground/30" aria-hidden />
        <Icono
          icono={p.tema === 'oscuro' ? Sun : Moon}
          etiqueta={p.tema === 'oscuro' ? 'Cambiar a tema claro' : 'Cambiar a tema oscuro'}
          onClick={() => cambiar({ tema: p.tema === 'oscuro' ? 'claro' : 'oscuro' })}
        />
        <Link to="/accesibilidad" className={boton} aria-label="Declaración de accesibilidad" title="Declaración de accesibilidad">
          <PersonStanding className="size-5" aria-hidden />
        </Link>
      </div>
    </div>
  )
}

function Icono({ icono: Svg, etiqueta, ...props }: { icono: LucideIcon; etiqueta: string } & ComponentProps<'button'>) {
  return (
    <button type="button" className={boton} aria-label={etiqueta} title={etiqueta} {...props}>
      <Svg className="size-5" aria-hidden />
    </button>
  )
}
