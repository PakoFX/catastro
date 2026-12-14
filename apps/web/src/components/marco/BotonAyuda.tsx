import { Link, useMatch } from '@tanstack/react-router'
import { ChevronDown, CircleHelp } from 'lucide-react'
import { Popover } from 'radix-ui'

import { useState } from 'react'

import { Asistente } from '@/components/inicio/Asistente'
import { Button } from '@/components/ui/button'
import { EncabezadoDesplegable, PanelDesplegable } from '@/components/ui/desplegable'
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
    <Popover.Root open={abierto} onOpenChange={abrir}>
      <Popover.Trigger asChild>
        <Button type="button" className={cn(clase, 'group gap-1.5 px-3 text-base transition-colors motion-reduce:transition-none [&:has(>svg)]:px-3')}>
          ¿Te ayudo? <ChevronDown className="size-4 group-aria-expanded:rotate-180" aria-hidden />
        </Button>
      </Popover.Trigger>
      <PanelDesplegable side={flotante ? 'top' : 'bottom'} className="w-[27rem]">
        <EncabezadoDesplegable titulo="Orientación de Catastro" />
        <div className="p-4">
          <Asistente cerrar={() => abrir(false)} />
        </div>
      </PanelDesplegable>
    </Popover.Root>
  )
}
