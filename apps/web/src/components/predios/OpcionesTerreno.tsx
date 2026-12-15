import { Building, Building2, CircleDashed, CircleHelp, Construction, House, HousePlus, LandPlot, type LucideIcon, Store, Warehouse } from 'lucide-react'
import type { Ref } from 'react'

import { OPCIONES_TERRENO } from '@/lib/terreno'

const ICONOS: Record<(typeof OPCIONES_TERRENO)[number]['valor'], LucideIcon> = {
  baldio: LandPlot,
  casa_1: House,
  casa_2: Building,
  casa_3: Building2,
  local: Store,
  casa_con_local: HousePlus,
  en_construccion: Construction,
  bodega_taller: Warehouse,
  otro: CircleHelp,
}

/**
 * #306: «¿Qué hay en el terreno?» como tarjetas con radio nativo (el patrón de `OpcionPago`), para quien no sabe de
 * catastro. `sinDeclarar` es el valor de «Por determinar»: el alta se pide igual y el Gestor lo verifica en la visita.
 */
export function OpcionesTerreno({
  valor,
  onCambiar,
  sinDeclarar,
  ref,
}: {
  valor: string
  onCambiar: (valor: string) => void
  sinDeclarar: string
  ref?: Ref<HTMLInputElement>
}) {
  // «Por determinar» va primero: es la que viene elegida y así se ve sin bajar.
  const opciones = [
    { valor: sinDeclarar, etiqueta: 'Por determinar', descripcion: 'Se verificará en la visita', icono: CircleDashed },
    ...OPCIONES_TERRENO.map((o) => ({ ...o, icono: ICONOS[o.valor] })),
  ]
  return (
    <fieldset className="flex flex-col gap-2">
      <legend className="mb-1 text-sm leading-none font-medium">¿Qué hay en el terreno? (opcional)</legend>
      <p className="text-sd text-muted-foreground">Solo nos orienta: el catastro lo verifica en la visita al terreno.</p>
      <div className="grid gap-2 sm:grid-cols-2">
        {opciones.map(({ valor: v, etiqueta, descripcion, icono: Icono }, i) => (
          // El borde elegido se engruesa con sombra interior, no con `border-2` (eso mueve 1 px todo).
          <label
            key={v}
            className="flex cursor-pointer items-start gap-3 rounded-md border border-border bg-card p-3 transition-colors hover:bg-muted has-checked:border-primary has-checked:bg-accent has-checked:shadow-[inset_0_0_0_1px_var(--color-primary)] has-focus-visible:outline-2 has-focus-visible:outline-ring"
          >
            <input
              ref={i === 0 ? ref : undefined}
              type="radio"
              name="terreno"
              value={v}
              checked={valor === v}
              onChange={() => onCambiar(v)}
              className="mt-1 size-4 shrink-0 accent-primary"
            />
            <Icono className="mt-0.5 size-5 shrink-0 text-primary" aria-hidden />
            <span className="flex flex-col">
              <span className="font-semibold">{etiqueta}</span>
              <span className="text-sd text-muted-foreground">{descripcion}</span>
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  )
}
