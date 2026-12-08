import type { ReactNode } from 'react'

import motivo from '@/assets/motivo-coatzacoalcos.webp'
import { Skeleton } from '@/components/ui/skeleton'
import { formatoPesos } from '@/lib/formato'
import { cn } from '@/lib/utils'

export function TarjetaTramite({ titulo, monto, vigencia, respuesta, children, seleccionado, onSeleccionar }: {
  titulo: string
  monto?: string
  vigencia: string
  respuesta: string
  children: ReactNode
  seleccionado: boolean
  onSeleccionar: () => void
}) {
  return (
    <label className={cn(
      'group relative isolate flex h-full overflow-hidden cursor-pointer flex-col gap-5 rounded-2xl border bg-card p-6 shadow-sm transition-[box-shadow,transform,background-color] duration-300 hover:-translate-y-1 hover:shadow-lg sm:p-8',
      seleccionado ? 'border-primary bg-secondary/30 ring-2 ring-primary/30' : 'border-border hover:border-progress',
    )}>
      <img src={motivo} alt="" className="pointer-events-none absolute -right-6 bottom-0 -z-10 w-80 max-w-full translate-y-1/2 opacity-5 invert sm:w-96 dark:invert-0" />
      <span className="flex items-start gap-4">
        <input type="radio" name="tipo-tramite" checked={seleccionado} onChange={onSeleccionar}
          className="mt-1 size-5 shrink-0 accent-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
          aria-label={`Seleccionar ${titulo}`} />
        <span className="flex min-w-0 flex-1 flex-wrap items-start justify-between gap-3">
          <span className="font-serif text-sh0 text-card-foreground">{titulo}</span>
          <span className="text-right">
            {monto ? <span className="block text-sh1 font-semibold text-primary">{formatoPesos(monto)}</span> : <Skeleton className="h-7 w-28" />}
            <span className="block text-sd text-muted-foreground">Pago en línea</span>
          </span>
        </span>
      </span>
      <span className="grid grid-cols-[auto_1fr] gap-x-5 gap-y-1 text-b1">
        <span className="text-muted-foreground">Vigencia</span><span>{vigencia}</span>
        <span className="text-muted-foreground">Respuesta</span><span>{respuesta}</span>
      </span>
      <span>
        <span className="mb-2 block font-semibold">Necesitas</span>
        <span className="flex flex-col gap-1 pl-5 text-b1 marker:text-primary [&>span]:list-item">{children}</span>
      </span>
    </label>
  )
}
