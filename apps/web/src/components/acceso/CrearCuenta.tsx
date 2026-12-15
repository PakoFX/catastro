import { Link } from '@tanstack/react-router'
import { ArrowRight, Building2, ChevronDown, UserRound, UserRoundPlus } from 'lucide-react'
import { Popover } from 'radix-ui'
import { useState } from 'react'

import { Button } from '@/components/ui/button'
import { EncabezadoDesplegable, PanelDesplegable } from '@/components/ui/desplegable'
import { cn } from '@/lib/utils'

const opciones = [
  { tipo: 'fisica', icono: UserRound, titulo: 'Persona física', descripcion: 'Para trámites a tu nombre.' },
  { tipo: 'moral', icono: Building2, titulo: 'Persona moral', descripcion: 'Para una empresa u organización.' },
] as const

export function OpcionesDeRegistro({ onElegir }: { onElegir?: () => void }) {
  return (
    <ul className="grid gap-2">
      {opciones.map(({ tipo, icono: Icono, titulo, descripcion }) => (
        <li key={tipo} className="min-w-0">
          <Link to="/registro" preload={false} search={{ tipo }} onClick={onElegir}
            className="flex min-h-16 items-center gap-3 rounded-lg border border-border bg-card px-3 py-2 text-foreground transition-colors hover:border-primary/40 hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring motion-reduce:transition-none">
            <span className="grid size-9 shrink-0 place-items-center rounded-lg bg-primary/10 text-primary">
              <Icono className="size-5" aria-hidden />
            </span>
            <span className="min-w-0 flex-1">
              <span className="block font-semibold">{titulo}</span>
              <span className="block text-sd text-muted-foreground">{descripcion}</span>
            </span>
            <ArrowRight className="size-4 shrink-0 text-primary" aria-hidden />
          </Link>
        </li>
      ))}
    </ul>
  )
}

export function CrearCuenta({ etiqueta = 'Crear mi cuenta', variante = 'outline', className }: {
  etiqueta?: string
  variante?: 'outline' | 'link'
  className?: string
}) {
  const [abierto, abrir] = useState(false)

  return (
    <Popover.Root open={abierto} onOpenChange={abrir}>
      <Popover.Trigger asChild>
        <Button type="button" variant={variante}
          className={cn('group gap-2 transition-colors motion-reduce:transition-none', className)}>
          <UserRoundPlus className="size-5" aria-hidden /> {etiqueta}
          <ChevronDown className="size-4 group-aria-expanded:rotate-180" aria-hidden />
        </Button>
      </Popover.Trigger>
      <PanelDesplegable align="start" className="w-88">
        <EncabezadoDesplegable titulo="¿Para quién es la cuenta?" />
        <div className="p-3"><OpcionesDeRegistro onElegir={() => abrir(false)} /></div>
      </PanelDesplegable>
    </Popover.Root>
  )
}
