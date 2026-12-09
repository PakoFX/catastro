import type { LucideIcon } from 'lucide-react'

import { Skeleton } from '@/components/ui/skeleton'

/** Tarjeta de dashboard: valor grande + etiqueta. `valor` undefined = cargando. */
export function Indicador({ titulo, valor, icono: Icono, detalle }: { titulo: string; valor?: number | string; icono?: LucideIcon; detalle?: string }) {
  return (
    <div className="flex h-full flex-col gap-2 rounded-xl border bg-card p-5 shadow-sm">
      <div className="flex items-center justify-between gap-2 text-sd text-muted-foreground">
        <span>{titulo}</span>
        {Icono && <Icono className="size-5 text-primary" aria-hidden />}
      </div>
      {valor === undefined ? (
        <Skeleton className="h-11 w-24" />
      ) : (
        <span className="text-h2 tabular-nums text-foreground">{typeof valor === 'number' ? valor.toLocaleString('es-MX') : valor}</span>
      )}
      {detalle && <span className="text-sd text-muted-foreground">{detalle}</span>}
    </div>
  )
}
