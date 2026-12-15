import { Bell } from 'lucide-react'
import { Popover } from 'radix-ui'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import { EncabezadoDesplegable, PanelDesplegable } from '@/components/ui/desplegable'

export function CampanaNotificaciones({ descripcion, aviso, total, children }: {
  descripcion: string
  total?: number
  aviso?: string
  children: ReactNode
}) {
  return (
    <Popover.Root>
      <Popover.Trigger asChild>
        <Button type="button" variant="ghost" size="icon" className="relative shrink-0 transition-colors aria-expanded:bg-accent aria-expanded:text-accent-foreground motion-reduce:transition-none"
          aria-label={aviso ? `Notificaciones, ${aviso}` : 'Notificaciones'}>
          <Bell aria-hidden />
          {total ? <span aria-hidden className="absolute top-0 right-0 min-w-5 rounded-full bg-primary px-1 text-xs leading-5 text-primary-foreground">{total > 99 ? '99+' : total}</span> : aviso && <span aria-hidden className="absolute top-2 right-2 size-2.5 rounded-full bg-primary ring-2 ring-card" />}
        </Button>
      </Popover.Trigger>
      <PanelDesplegable side="bottom" className={total != null ? 'w-[42rem]' : 'w-[25rem]'}>
        <EncabezadoDesplegable titulo="Notificaciones" descripcion={descripcion} />
        <div className="grid gap-3 p-4 text-b1">{children}</div>
      </PanelDesplegable>
    </Popover.Root>
  )
}
