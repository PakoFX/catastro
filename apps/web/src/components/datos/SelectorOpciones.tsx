import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { cn } from '@/lib/utils'

export function ListaOpciones({
  id,
  valor,
  opciones,
  onCambiar,
  disabled,
  vacio,
  todos,
  placeholder,
  triggerClassName,
}: {
  id?: string
  valor?: string
  opciones: { valor: string; etiqueta: string }[]
  onCambiar: (valor?: string) => void
  disabled?: boolean
  vacio?: string
  todos?: string
  placeholder?: string
  triggerClassName?: string
}) {
  const vacioValor = vacio ? '__vacio' : undefined
  const todosValor = todos ? '__todos' : undefined

  return (
    <Select
      value={valor ?? vacioValor ?? todosValor ?? ''}
      onValueChange={(value) => {
        if (value === vacioValor || value === todosValor) onCambiar(undefined)
        else onCambiar(value)
      }}
      disabled={disabled}
    >
      {/* #985: un texto largo se recorta con «…» dentro de su caja en vez de salirse y encimarse con el filtro de al lado. */}
      <SelectTrigger id={id} className={cn('w-full min-w-0 *:data-[slot=select-value]:block *:data-[slot=select-value]:min-w-0 *:data-[slot=select-value]:truncate', triggerClassName)}>
        <SelectValue placeholder={placeholder} />
      </SelectTrigger>
      <SelectContent>
        {vacio && vacioValor && <SelectItem value={vacioValor}>{vacio}</SelectItem>}
        {todos && todosValor && <SelectItem value={todosValor}>{todos}</SelectItem>}
        {opciones.map((opcion) => (
          <SelectItem key={opcion.valor} value={opcion.valor}>
            {opcion.etiqueta}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

export function SelectorOpciones({
  id,
  etiqueta,
  valor,
  opciones,
  onCambiar,
  disabled,
  vacio,
  todos,
  placeholder,
  className,
  triggerClassName,
}: {
  id: string
  etiqueta: string
  valor?: string
  opciones: { valor: string; etiqueta: string }[]
  onCambiar: (valor?: string) => void
  disabled?: boolean
  vacio?: string
  todos?: string
  placeholder?: string
  className?: string
  triggerClassName?: string
}) {
  return (
    <div className={cn('grid gap-1.5', className)}>
      <Label htmlFor={id}>{etiqueta}</Label>
      <ListaOpciones
        id={id}
        valor={valor}
        opciones={opciones}
        onCambiar={onCambiar}
        disabled={disabled}
        vacio={vacio}
        todos={todos}
        placeholder={placeholder}
        triggerClassName={triggerClassName}
      />
    </div>
  )
}
