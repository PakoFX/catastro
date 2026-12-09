import { Search } from 'lucide-react'
import { useState, type ReactNode } from 'react'

import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { cn } from '@/lib/utils'

const TODOS = '__todos'

/** Barra de filtros en una fila sobre la tabla. */
export function BarraFiltros({ children }: { children: ReactNode }) {
  return <div className="flex flex-wrap items-end gap-3">{children}</div>
}

/** Búsqueda de texto: se aplica al dar Enter (no en cada tecla, para no saturar la API). */
export function FiltroTexto({ etiqueta, valor, onCambiar, placeholder }: { etiqueta: string; valor?: string; onCambiar: (v?: string) => void; placeholder?: string }) {
  const [texto, setTexto] = useState(valor ?? '')
  return (
    <form
      role="search"
      className="grid min-w-64 flex-1 gap-1.5"
      onSubmit={(e) => {
        e.preventDefault()
        onCambiar(texto.trim() || undefined)
      }}
    >
      <Label htmlFor="filtro-texto">{etiqueta}</Label>
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-5 -translate-y-1/2 text-muted-foreground" aria-hidden />
        <Input id="filtro-texto" type="search" value={texto} onChange={(e) => setTexto(e.target.value)} placeholder={placeholder} className="pl-10" />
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
    <div className={cn('grid w-48 gap-1.5', className)}>
      <Label htmlFor={id}>{etiqueta}</Label>
      <Select value={valor ?? TODOS} onValueChange={(v) => onCambiar(v === TODOS ? undefined : v)}>
        <SelectTrigger id={id} className="w-full">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem value={TODOS}>Todos</SelectItem>
          {opciones.map((o) => (
            <SelectItem key={o.valor} value={o.valor}>
              {o.etiqueta}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </div>
  )
}
