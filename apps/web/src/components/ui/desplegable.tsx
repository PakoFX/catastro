import { X } from 'lucide-react'
import { Popover } from 'radix-ui'
import type { ComponentProps, ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

export function PanelDesplegable({ className, ...props }: ComponentProps<typeof Popover.Content>) {
  return (
    <Popover.Portal>
      <Popover.Content align="end" sideOffset={8} collisionPadding={12} data-slot="panel-desplegable"
        className={cn(
          'z-40 max-h-(--radix-popover-content-available-height) w-96 max-w-(--radix-popover-content-available-width) overflow-y-auto overscroll-contain rounded-xl border border-border bg-background text-foreground shadow-xl outline-none [scrollbar-gutter:stable]',
          className,
        )}
        {...props} />
    </Popover.Portal>
  )
}

export function EncabezadoDesplegable({ titulo, descripcion, acciones }: { titulo: string; descripcion?: string; acciones?: ReactNode }) {
  return (
    <div className="flex items-start justify-between gap-3 border-b border-border bg-card py-3 pr-3 pl-4">
      <div className="min-w-0 self-center">
        <Popover.Title className="font-semibold text-primary">{titulo}</Popover.Title>
        {descripcion && <Popover.Description className="mt-1 text-sd text-muted-foreground">{descripcion}</Popover.Description>}
      </div>
      <div className="flex shrink-0 items-center gap-1">
      {acciones}
      <Popover.Close asChild>
        <Button type="button" size="icon" variant="ghost" className="size-11 rounded-lg transition-colors motion-reduce:transition-none" aria-label="Cerrar">
          <X className="size-5" aria-hidden />
        </Button>
      </Popover.Close>
      </div>
    </div>
  )
}
