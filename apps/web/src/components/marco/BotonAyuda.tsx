import { Link, useMatch } from '@tanstack/react-router'
import { CircleHelp } from 'lucide-react'

import { useState } from 'react'

import { Asistente } from '@/components/inicio/Asistente'
import { Dialog, DialogContent, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'

export function BotonAyuda() {
  const [abierto, abrir] = useState(false)
  const enAyudaPersonal = useMatch({ from: '/personal/ayuda', shouldThrow: false })
  const personal = useMatch({ from: '/personal', shouldThrow: false })
  if (enAyudaPersonal) return null
  if (personal) return (
    <Button asChild size="icon" title="Ayuda" className="rounded-full shadow-md">
      <Link to="/personal/ayuda"><CircleHelp aria-hidden /><span className="sr-only">Ayuda</span></Link>
    </Button>
  )

  return (
    <Dialog open={abierto} onOpenChange={abrir}>
      <DialogTrigger asChild>
        <Button className="rounded-full px-3 text-base shadow-md">¿Te ayudo?</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto" aria-describedby={undefined}>
        <DialogTitle className="sr-only">Orientación de Catastro</DialogTitle>
        <Asistente cerrar={() => abrir(false)} />
      </DialogContent>
    </Dialog>
  )
}
