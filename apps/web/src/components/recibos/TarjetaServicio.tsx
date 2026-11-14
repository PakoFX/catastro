import { Droplet, House, Zap } from 'lucide-react'
import type { ComponentProps } from 'react'

import { Chip } from '@/components/datos/Chip'
import type { ResumenServicioOutput } from '@/lib/api/modelos'
import { formatoDia, formatoPesos } from '@/lib/formato'
import { SERVICIOS, type Servicio, estadoRecibo } from '@/lib/recibos'
import { cn } from '@/lib/utils'

const ICONOS = { luz: Zap, agua: Droplet, predial: House }

/** Tarjeta de un servicio: cuenta, último importe y su estado. Es un botón que elige la pestaña. */
export function TarjetaServicio({
  resumen,
  servicio,
  activa,
  className,
  ...props
}: { resumen?: ResumenServicioOutput; servicio: Servicio; activa: boolean } & ComponentProps<'button'>) {
  const Icono = ICONOS[servicio]
  const ultimo = resumen?.ultimo
  const cuenta = resumen?.cuentas[0]?.numero_cuenta ?? ultimo?.numero_cuenta
  const proveedor = resumen?.cuentas[0]?.proveedor ?? (servicio === 'predial' ? 'Tesorería municipal' : undefined)
  const estado = ultimo && estadoRecibo(ultimo.estado)
  return (
    <button
      type="button"
      aria-pressed={activa}
      className={cn(
        'flex min-h-40 min-w-0 flex-1 basis-70 flex-col gap-3 rounded-lg border bg-card p-5 text-left shadow-[inset_0_0_0_2px_transparent] transition-shadow hover:bg-accent focus-visible:outline-2 focus-visible:outline-ring',
        activa && 'shadow-[inset_0_0_0_2px_var(--primary)]',
        className,
      )}
      {...props}
    >
      <span className="flex items-center gap-3">
        <span className="grid size-11 shrink-0 place-items-center rounded-full bg-muted text-primary">
          <Icono className="size-5" aria-hidden />
        </span>
        <span className="min-w-0 flex-1">
          <span className="block font-bold">{SERVICIOS[servicio].nombre}</span>
          <span className="block truncate text-sd text-muted-foreground">
            {cuenta ? (
              <>
                {proveedor} · <span className="font-mono">{SERVICIOS[servicio].cuenta} {cuenta}</span>
              </>
            ) : (
              'Sin servicio vinculado'
            )}
          </span>
        </span>
      </span>
      <span className="mt-auto flex items-end justify-between gap-3">
        <span>
          <span className="block text-sh0 font-bold tabular-nums">{ultimo ? formatoPesos(ultimo.importe) : '—'}</span>
          <span className="block text-sd text-muted-foreground">
            {!ultimo ? 'Sin recibos' : ultimo.pagado_en ? `Pagado ${formatoDia(ultimo.pagado_en)}` : `Vence ${formatoDia(ultimo.fecha_limite)}`}
          </span>
        </span>
        {estado && (
          <Chip tono={estado.tono} tamano="chico">
            {estado.etiqueta}
          </Chip>
        )}
      </span>
    </button>
  )
}
