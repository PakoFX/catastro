import { Bell } from 'lucide-react'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'

export function CampanaNotificaciones({ descripcion, aviso, children }: {
  descripcion: string
  aviso?: string
  children: ReactNode
}) {
  return (
    <Dialog>
      <DialogTrigger asChild>
        <Button variant="ghost" size="icon" className="relative shrink-0"
          aria-label={aviso ? `Notificaciones, ${aviso}` : 'Notificaciones'}>
          <Bell aria-hidden />
          {aviso && <span aria-hidden className="absolute top-2 right-2 size-2.5 rounded-full bg-primary ring-2 ring-card" />}
        </Button>
      </DialogTrigger>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>Notificaciones</DialogTitle>
          <DialogDescription>{descripcion}</DialogDescription>
        </DialogHeader>
        {children}
      </DialogContent>
    </Dialog>
  )
}
