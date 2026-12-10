import { CheckIcon, ChevronDownIcon } from 'lucide-react'
import { useId, useRef, useState, type KeyboardEvent } from 'react'

import { Input } from '@/components/ui/input'
import { cn } from '@/lib/utils'

export type OpcionBuscable = { valor: string; etiqueta: string; detalle?: string }

const normalizar = (texto: string) => texto.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim()

/**
 * Lista desplegable con buscador integrado (#490). Se despliega en su lugar, sin capa flotante, para no pelear con la
 * trampa de foco del diálogo que la contiene. Al abrirla el foco cae en el buscador; las flechas recorren lo que queda,
 * Enter elige y Escape la cierra. Muestra hasta `maximo` opciones para que la lista no se vuelva un martirio.
 */
export function ListaBuscable({
  id,
  etiqueta,
  valor,
  opciones,
  onCambiar,
  placeholder,
  buscar,
  vacio = 'Nada coincide con la búsqueda',
  maximo = 50,
  invalido,
}: {
  id?: string
  /** Nombre accesible de la lista (p. ej. «Región»). */
  etiqueta: string
  valor?: string
  opciones: readonly OpcionBuscable[]
  onCambiar: (valor: string) => void
  placeholder: string
  /** Texto de ayuda del buscador. */
  buscar: string
  vacio?: string
  maximo?: number
  invalido?: boolean
}) {
  const lista = useId()
  const [abierta, setAbierta] = useState(false)
  const [texto, setTexto] = useState('')
  const [activa, setActiva] = useState(0)
  const boton = useRef<HTMLButtonElement>(null)
  const contenedor = useRef<HTMLUListElement>(null)
  const termino = normalizar(texto)
  const coincidencias = termino ? opciones.filter((o) => normalizar(`${o.etiqueta} ${o.detalle ?? ''}`).includes(termino)) : opciones
  const visibles = coincidencias.slice(0, maximo)
  const elegida = opciones.find((o) => o.valor === valor)

  const abrir = () => {
    setTexto('')
    setActiva(Math.max(0, opciones.findIndex((x) => x.valor === valor)))
    setAbierta(true)
  }
  const cerrar = () => {
    setAbierta(false)
    boton.current?.focus()
  }
  const elegir = (v: string) => {
    onCambiar(v)
    cerrar()
  }
  const mover = (i: number) => {
    const siguiente = Math.max(0, Math.min(visibles.length - 1, i))
    setActiva(siguiente)
    contenedor.current?.children[siguiente]?.scrollIntoView({ block: 'nearest' })
  }
  const teclas = (e: KeyboardEvent) => {
    if (e.key === 'ArrowDown') mover(activa + 1)
    else if (e.key === 'ArrowUp') mover(activa - 1)
    else if (e.key === 'Enter' && visibles[activa]) elegir(visibles[activa].valor)
    else if (e.key === 'Escape') cerrar()
    else return
    e.preventDefault()
    e.stopPropagation()
  }

  return (
    <div className="flex flex-col gap-2">
      <button
        ref={boton}
        id={id}
        type="button"
        role="combobox"
        aria-label={elegida ? `${etiqueta}: ${elegida.etiqueta}` : etiqueta}
        aria-expanded={abierta}
        aria-controls={lista}
        aria-invalid={invalido || undefined}
        onClick={() => (abierta ? cerrar() : abrir())}
        className="flex h-12 w-full items-center justify-between gap-2 rounded-sm border border-input bg-background px-3 py-2 text-left text-b1 shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 aria-invalid:border-destructive dark:bg-input/30"
      >
        <span className={cn('line-clamp-1', !elegida && 'text-muted-foreground')}>{elegida?.etiqueta ?? placeholder}</span>
        <ChevronDownIcon aria-hidden className={cn('size-4 shrink-0 text-muted-foreground transition-transform', abierta && 'rotate-180')} />
      </button>
      {abierta && (
        <div className="flex flex-col gap-2 rounded-md border bg-popover p-2 text-popover-foreground shadow-md">
          <Input
            autoFocus
            type="search"
            aria-label={buscar}
            aria-controls={lista}
            aria-activedescendant={visibles[activa] ? `${lista}-${activa}` : undefined}
            placeholder={buscar}
            value={texto}
            onChange={(e) => {
              setTexto(e.target.value)
              setActiva(0)
            }}
            onKeyDown={teclas}
          />
          <ul ref={contenedor} id={lista} role="listbox" aria-label={etiqueta} className="max-h-56 overflow-y-auto">
            {visibles.map((o, i) => (
              <li
                key={o.valor}
                id={`${lista}-${i}`}
                role="option"
                aria-selected={o.valor === valor}
                onPointerMove={() => setActiva(i)}
                onClick={() => elegir(o.valor)}
                className={cn('flex cursor-pointer items-center gap-2 rounded-sm px-2 py-2 text-b1', i === activa && 'bg-accent text-accent-foreground')}
              >
                <CheckIcon aria-hidden className={cn('size-4 shrink-0', o.valor !== valor && 'invisible')} />
                <span className="flex-1">{o.etiqueta}</span>
                {o.detalle && <span className="text-sd text-muted-foreground">{o.detalle}</span>}
              </li>
            ))}
          </ul>
          <p role="status" className="min-h-5 px-2 text-sd text-muted-foreground">
            {visibles.length === 0 ? vacio : coincidencias.length > visibles.length ? `Mostrando ${visibles.length} de ${coincidencias.length}; escribe para acotar` : ''}
          </p>
        </div>
      )}
    </div>
  )
}
