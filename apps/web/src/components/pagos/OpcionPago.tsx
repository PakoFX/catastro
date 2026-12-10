import type { ComponentType, ReactNode } from 'react'

import { cn } from '@/lib/utils'

/**
 * Tarjeta con radio nativo. Lo que va en `children` (el formulario de tarjeta) está
 * SIEMPRE renderizado para que nada brinque al cambiar de opción: atenuado si no está
 * elegida, y escribir en él la elige.
 */
export function OpcionPago({
  valor,
  elegido,
  onElegir,
  icono: Icono,
  titulo,
  descripcion,
  children,
}: {
  valor: string
  elegido: boolean
  onElegir: (valor: string) => void
  icono: ComponentType<{ className?: string; 'aria-hidden'?: boolean }>
  titulo: string
  descripcion: string
  children?: ReactNode
}) {
  return (
    // El borde elegido se engruesa con sombra interior, no con `border-2` (eso mueve 1 px todo).
    <div
      className="rounded-md border border-border bg-card has-checked:border-primary has-checked:bg-accent has-checked:shadow-[inset_0_0_0_1px_var(--color-primary)]"
      onFocusCapture={(e) => {
        if (e.target instanceof HTMLInputElement && e.target.type !== 'radio') onElegir(valor)
      }}
    >
      <label className="flex cursor-pointer gap-3 p-4">
        <input
          type="radio"
          name="metodo"
          value={valor}
          checked={elegido}
          onChange={() => onElegir(valor)}
          className="mt-1 size-4 accent-primary"
        />
        <span className="flex flex-col gap-1">
          <span className="flex items-center gap-2 font-semibold">
            <Icono className="size-4" aria-hidden /> {titulo}
          </span>
          <span className="text-sd text-muted-foreground">{descripcion}</span>
        </span>
      </label>
      {children && <div className={cn('px-4 pb-4 transition-opacity sm:pl-11', !elegido && '[&_input]:opacity-60')}>{children}</div>}
    </div>
  )
}
