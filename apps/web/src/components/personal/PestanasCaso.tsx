import { createLink } from '@tanstack/react-router'
import type { ComponentProps } from 'react'

export type FiltroCaso = 'mios' | 'libres' | 'devueltos' | 'cobros' | undefined

const PESTANAS: { caso: FiltroCaso; etiqueta: string; soloGestor?: true; soloCobros?: true }[] = [
  { caso: 'mios', etiqueta: 'Míos', soloGestor: true },
  { caso: 'libres', etiqueta: 'Libres' },
  { caso: 'devueltos', etiqueta: 'Devueltos' },
  // #826 (RF-COB-01): todos los trámites con cobros propuestos que esperan al Director, no solo los recientes.
  { caso: 'cobros', etiqueta: 'Cobros por autorizar', soloCobros: true },
  { caso: undefined, etiqueta: 'Todos' },
]

// TanStack marcaría activas todas (misma ruta): `aria-current` lo decide la pestaña, como en el menú del personal.
const Pestana = createLink(function Enlace({ actual, ...props }: ComponentProps<'a'> & { actual: boolean }) {
  return <a {...props} aria-current={actual ? 'page' : undefined} />
})

const pestana =
  'inline-flex min-h-11 items-center rounded-md px-4 text-sd font-semibold text-muted-foreground hover:bg-card hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring aria-[current=page]:bg-card aria-[current=page]:text-primary aria-[current=page]:shadow-sm'

/**
 * #685: de quién es el caso, como pestañas arriba de la bandeja (antes era un filtro más). Cambian la URL, así que son
 * enlaces con `aria-current`, no un `tablist`. «Míos» solo tiene sentido para quien lleva casos (el Gestor);
 * «Cobros por autorizar», para quien los autoriza (el Director).
 */
export function PestanasCaso({ caso, gestor, cobros = false }: { caso: FiltroCaso; gestor: boolean; cobros?: boolean }) {
  return (
    <nav aria-label="Casos" className="flex w-fit max-w-full flex-wrap gap-1 rounded-lg bg-muted p-1">
      {PESTANAS.filter((p) => (gestor || !p.soloGestor) && (cobros || !p.soloCobros)).map((p) => (
        <Pestana
          key={p.etiqueta}
          from="/personal/bandeja/"
          to="/personal/bandeja"
          search={(s) => ({ ...s, caso: p.caso, pagina: 1 })}
          actual={p.caso === caso}
          className={pestana}
        >
          {p.etiqueta}
        </Pestana>
      ))}
    </nav>
  )
}
