import { Link, useMatch } from '@tanstack/react-router'
import { CircleHelp } from 'lucide-react'

import { useState } from 'react'

import { Asistente } from '@/components/inicio/Asistente'
import { Dialog, DialogContent, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

export function BotonAyuda({ flotante = false }: { flotante?: boolean }) {
  const [abierto, abrir] = useState(false)
  const enAyudaPersonal = useMatch({ from: '/personal/ayuda', shouldThrow: false })
  const personal = useMatch({ from: '/personal', shouldThrow: false })
  const clase = cn('rounded-full shadow-md', flotante && 'fixed right-4 bottom-4 z-20 sm:right-6 sm:bottom-6')
  if (enAyudaPersonal) return null
  if (personal) return (
    <Button asChild title="Ayuda" className={cn(clase, 'size-12 p-0')}>
      <Link to="/personal/ayuda"><CircleHelp aria-hidden /><span className="sr-only">Ayuda</span></Link>
    </Button>
  )

  return (
    <Dialog open={abierto} onOpenChange={abrir}>
      <DialogTrigger asChild>
        <Button className={cn(clase, 'px-3 text-base')}>¿Te ayudo?</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto" aria-describedby={undefined}>
        <DialogTitle className="sr-only">Orientación de Catastro</DialogTitle>
        <Asistente cerrar={() => abrir(false)} />
      </DialogContent>
    </Dialog>
  )
}
