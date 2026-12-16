import { Bell } from 'lucide-react'
import { Popover } from 'radix-ui'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import { EncabezadoDesplegable, PanelDesplegable } from '@/components/ui/desplegable'

export function CampanaNotificaciones({ descripcion, aviso, total, acciones, children }: {
  descripcion: string
  /** Botones de icono junto a «Cerrar», p. ej. marcar todas como leídas (#1117). */
  acciones?: ReactNode
  total?: number
  aviso?: string
  children: ReactNode
}) {
  const cifra = total ? (total > 99 ? '99+' : String(total)) : null
  // La cifra visible también va en el nombre accesible (WCAG 2.5.3, nombre que coincide con lo que se ve).
  const nombre = aviso ? `Notificaciones, ${aviso}${cifra ? `, ${cifra} sin leer` : ''}` : 'Notificaciones'
  return (
    <Popover.Root>
      <Popover.Trigger asChild>
        <Button type="button" variant="ghost" size="icon" className="relative shrink-0 transition-colors aria-expanded:bg-accent aria-expanded:text-accent-foreground motion-reduce:transition-none"
          aria-label={nombre}>
          <Bell aria-hidden />
          {cifra ? <span aria-hidden className="absolute top-0 right-0 min-w-5 rounded-full bg-primary px-1 text-xs leading-5 text-primary-foreground">{cifra}</span> : aviso && <span aria-hidden className="absolute top-2 right-2 size-2.5 rounded-full bg-primary ring-2 ring-card" />}
        </Button>
      </Popover.Trigger>
      <PanelDesplegable side="bottom" className={total != null ? 'w-[42rem]' : 'w-[25rem]'}>
        <EncabezadoDesplegable titulo="Notificaciones" descripcion={descripcion} acciones={acciones} />
        <div className="grid gap-3 p-4 text-b1">{children}</div>
      </PanelDesplegable>
    </Popover.Root>
  )
}
