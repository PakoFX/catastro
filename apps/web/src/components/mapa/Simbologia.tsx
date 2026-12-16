import { cn } from '@/lib/utils'

import type { Base } from './estilo'

const LEYENDA = [
  ['Casa', 'bg-(--mapa-casa-0)'],
  ['Edificio', 'bg-(--mapa-edificio-0)'],
  ['Comercio', 'bg-(--mapa-comercio-0)'],
  ['Industria', 'bg-(--mapa-industria-0)'],
  ['Público', 'bg-(--mapa-publico-0)'],
  ['Escuela', 'bg-(--mapa-escuela-0)'],
  ['En obra', 'bg-(--mapa-obra-0)'],
  ['Baldío', 'bg-(--mapa-baldio)'],
] as const

type Props = { base: Base; vista: 'propios' | 'visor' | 'editor' | 'propuesta' | 'punto'; rotuloReferencia?: string; className?: string }

export function Simbologia({ base, vista, rotuloReferencia = 'Referencia', className }: Props) {
  const satelite = base === 'satelite'
  const linea = satelite ? 'border-(--snd-neutro-100)' : 'border-primary'
  const colonia = satelite ? 'border-(--mapa-colonia-satelite)' : 'border-(--mapa-colonia)'
  const categorias = vista === 'propios' || vista === 'visor'

  const trazos: [string, string][] = [
    ['Colonia', 'w-5 border-t-2 border-dashed ' + colonia],
    ['Región', 'w-5 border-t-2 ' + linea],
    ['Manzana', 'w-5 border-t ' + linea],
  ]
  if (vista === 'propios') trazos.push(['Predio propio', 'h-3 w-4 border-2 ' + linea])
  if (categorias) trazos.push(['Selección', 'h-3 w-4 border-2 border-progress'])
  if (vista === 'editor') {
    trazos.push(
      ['Predio existente', 'h-3 w-4 border ' + (satelite ? linea : 'border-muted-foreground')],
      ['Trazo', 'h-3 w-4 border-2 border-primary'],
      [rotuloReferencia, 'w-5 border-t-2 border-dashed border-progress'],
    )
  }

  return (
    <ul
      aria-label="Simbología del mapa"
      className={cn(
        'flex flex-wrap items-center justify-center gap-x-3 gap-y-1 bg-background px-2 py-1.5 text-xs [&>li]:flex [&>li]:items-center [&>li]:gap-1',
        // El botón flotante de Ayuda del personal ocupa la esquina inferior derecha.
        vista === 'visor' && 'pr-20',
        className,
      )}
    >
      {trazos.map(([texto, clase]) => (
        <li key={texto}>
          <span aria-hidden className={satelite ? 'grid h-4 w-6 place-items-center rounded-xs bg-(--snd-neutro-800)' : 'grid w-6 place-items-center'}>
            <span className={clase} />
          </span>
          {texto}
        </li>
      ))}
      {categorias && LEYENDA.map(([texto, color]) => (
        <li key={texto}>
          <span aria-hidden className={'size-3 rounded-xs border border-border ' + color} />
          {texto}
        </li>
      ))}
    </ul>
  )
}
