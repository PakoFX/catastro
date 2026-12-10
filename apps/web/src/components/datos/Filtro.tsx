import { Search } from 'lucide-react'
import { useId, useState, type ReactNode } from 'react'

import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { SelectorOpciones } from '@/components/datos/SelectorOpciones'

/** Barra de filtros en una fila sobre la tabla. */
export function BarraFiltros({ children }: { children: ReactNode }) {
  return <div className="flex flex-wrap items-end gap-3">{children}</div>
}

/** Búsqueda de texto: se aplica al dar Enter (no en cada tecla, para no saturar la API). */
export function FiltroTexto({ etiqueta, valor, onCambiar, placeholder }: { etiqueta: string; valor?: string; onCambiar: (v?: string) => void; placeholder?: string }) {
  const id = useId()
  const [texto, setTexto] = useState(valor ?? '')
  return (
    <form
      role="search"
      className="grid w-full min-w-0 flex-1 sm:min-w-64 gap-1.5"
      onSubmit={(e) => {
        e.preventDefault()
        onCambiar(texto.trim() || undefined)
      }}
    >
      <Label htmlFor={id}>{etiqueta}</Label>
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-5 -translate-y-1/2 text-muted-foreground" aria-hidden />
        <Input id={id} type="search" value={texto} onChange={(e) => setTexto(e.target.value)} placeholder={placeholder} className="pl-10" />
      </div>
    </form>
  )
}

/** Lista desplegable con opción "Todos". */
export function FiltroOpciones({
  id,
  etiqueta,
  valor,
  opciones,
  onCambiar,
  className,
}: {
  id: string
  etiqueta: string
  valor?: string
  opciones: { valor: string; etiqueta: string }[]
  onCambiar: (v?: string) => void
  className?: string
}) {
  return (
    <SelectorOpciones
      id={id}
      etiqueta={etiqueta}
      valor={valor}
      opciones={opciones}
      onCambiar={onCambiar}
      todos="Todos"
      className={className ?? 'w-full sm:w-48'}
    />
  )
}
