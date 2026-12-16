import { Link } from '@tanstack/react-router'
import { AArrowDown, AArrowUp, ALargeSmall, Moon, PersonStanding, Sun } from 'lucide-react'
import { Popover } from 'radix-ui'
import { useEffect, useState } from 'react'

import { Button } from '@/components/ui/button'
import { aplicarPreferencias, leerPreferencias, type Preferencias } from '@/lib/preferencias'

const NIVELES = ['normal', 'grande', 'muy-grande'] as const
const opcion = 'h-auto min-h-12 justify-start px-3 text-left whitespace-normal'

export function BotonAccesibilidad() {
  const [preferencias, setPreferencias] = useState(leerPreferencias)
  useEffect(() => aplicarPreferencias(preferencias), [preferencias])
  const cambiar = (cambio: Partial<Preferencias>) => setPreferencias((actual) => ({ ...actual, ...cambio }))
  const nivel = NIVELES.indexOf(preferencias.texto)
  const oscuro = preferencias.tema === 'oscuro'

  return (
    <Popover.Root>
      <Popover.Trigger asChild>
        <Button type="button" variant="ghost" size="icon" className="size-9 rounded-full border border-border bg-card text-primary shadow-md hover:bg-primary hover:text-primary-foreground" aria-label="Accesibilidad" title="Accesibilidad">
          <PersonStanding className="size-5" aria-hidden />
        </Button>
      </Popover.Trigger>
      <Popover.Portal>
        <Popover.Content side="top" align="end" sideOffset={8} collisionPadding={8}
          className="z-40 grid max-h-(--radix-popover-content-available-height) w-72 max-w-(--radix-popover-content-available-width) gap-2 overflow-y-auto rounded-lg border border-border bg-popover p-3 text-popover-foreground shadow-lg">
          <Popover.Title className="px-3 text-sh1">Accesibilidad</Popover.Title>
          <div role="group" aria-label="Tamaño del texto" className="grid gap-1">
            <Button type="button" variant="ghost" className={opcion} disabled={nivel === 0} onClick={() => cambiar({ texto: NIVELES[nivel - 1] })}>
              <AArrowDown aria-hidden /> Reducir texto
            </Button>
            <Button type="button" variant="ghost" className={opcion} disabled={nivel === 0} onClick={() => cambiar({ texto: 'normal' })}>
              <ALargeSmall aria-hidden /> Texto normal
            </Button>
            <Button type="button" variant="ghost" className={opcion} disabled={nivel === NIVELES.length - 1} onClick={() => cambiar({ texto: NIVELES[nivel + 1] })}>
              <AArrowUp aria-hidden /> Agrandar texto
            </Button>
          </div>
          <div className="grid gap-1 border-t border-border pt-2">
            <Button type="button" variant="ghost" className={opcion} aria-pressed={oscuro} onClick={() => cambiar({ tema: oscuro ? 'claro' : 'oscuro' })}>
              {oscuro ? <Sun aria-hidden /> : <Moon aria-hidden />} Tema oscuro
            </Button>
            <Popover.Close asChild>
              <Button asChild variant="ghost" className={opcion}>
                <Link to="/accesibilidad"><PersonStanding aria-hidden /> Declaración de accesibilidad</Link>
              </Button>
            </Popover.Close>
          </div>
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  )
}
