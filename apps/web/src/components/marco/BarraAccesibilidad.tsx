import { Link } from '@tanstack/react-router'
import { Moon, Sun } from 'lucide-react'
import { useEffect, useState } from 'react'

import { aplicarPreferencias, leerPreferencias, type Preferencias } from '@/lib/preferencias'

const boton =
  'flex h-8 min-w-8 items-center justify-center rounded-sm px-2 font-semibold hover:bg-white/10 focus-visible:outline-2 focus-visible:outline-table-header-foreground aria-pressed:bg-table-header-foreground aria-pressed:text-table-header'

/** Tamaño de texto y tema claro/oscuro (WCAG 1.4.4 y 1.4.3). Se recuerdan en este navegador. */
export function BarraAccesibilidad() {
  const [p, setP] = useState(leerPreferencias)
  useEffect(() => aplicarPreferencias(p), [p])
  const cambiar = (cambio: Partial<Preferencias>) => setP((actual) => ({ ...actual, ...cambio }))

  return (
    <div className="border-b border-table-header-foreground/20 bg-table-header text-table-header-foreground">
      <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-end gap-x-4 gap-y-1 px-4 py-1 text-sd sm:px-6">
        <div role="group" aria-label="Tamaño del texto" className="flex items-center gap-1">
          <span className="mr-1 opacity-90">Texto</span>
          <button type="button" className={boton} aria-pressed={p.texto === 'normal'} onClick={() => cambiar({ texto: 'normal' })} aria-label="Texto normal">
            A
          </button>
          <button type="button" className={`${boton} text-b1`} aria-pressed={p.texto === 'grande'} onClick={() => cambiar({ texto: 'grande' })} aria-label="Texto grande">
            A+
          </button>
          <button type="button" className={`${boton} text-sh1`} aria-pressed={p.texto === 'muy-grande'} onClick={() => cambiar({ texto: 'muy-grande' })} aria-label="Texto muy grande">
            A++
          </button>
        </div>
        <button
          type="button"
          className={`${boton} gap-2`}
          onClick={() => cambiar({ tema: p.tema === 'oscuro' ? 'claro' : 'oscuro' })}
          aria-label={p.tema === 'oscuro' ? 'Cambiar a tema claro' : 'Cambiar a tema oscuro'}
        >
          {p.tema === 'oscuro' ? <Sun className="size-4" aria-hidden /> : <Moon className="size-4" aria-hidden />}
          {p.tema === 'oscuro' ? 'Claro' : 'Oscuro'}
        </button>
        <Link to="/accesibilidad" className="underline-offset-4 hover:underline">
          Accesibilidad
        </Link>
      </div>
    </div>
  )
}
