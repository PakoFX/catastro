import { useState } from 'react'
import { z } from 'zod'

import { MapaTematicoColonias } from '@/components/estadisticas/MapaTematicoColonias'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'

type Colonia = { colonia_id?: number | null; porcentajes: number[] }
const indiceServicio = z.coerce.number().int().nonnegative()

/** RF-EST-02: un solo tono, más intenso = mayor cobertura del servicio elegido. */
export function MapaCobertura({ servicios, colonias }: { servicios: string[]; colonias?: Colonia[] }) {
  const [servicio, setServicio] = useState(0)
  const nombre = servicios[servicio]?.toLowerCase() ?? 'servicios'
  const valores = new Map<number, { intensidad: number; etiqueta: string }>()
  for (const c of colonias ?? []) {
    if (c.colonia_id == null) continue
    const intensidad = c.porcentajes[servicio] ?? 0
    valores.set(c.colonia_id, { intensidad, etiqueta: `${Math.round(intensidad)} % con ${nombre}` })
  }

  return (
    <MapaTematicoColonias
      titulo="Mapa de cobertura por colonia"
      descripcion={`Mapa de colonias según cobertura de ${nombre}. La tabla de cobertura tiene los mismos datos.`}
      valores={valores}
      sinDatos="Sin predios con este filtro"
      leyenda={(
        <>
          <span className="flex w-full items-center gap-3 whitespace-nowrap sm:w-72">
            0 %
            <span className="h-3 min-w-0 flex-1 rounded-sm bg-linear-to-r from-primary/10 to-primary/75" />
            100 %
          </span>
          <span className="flex items-center gap-3 whitespace-nowrap">
            <span className="size-3 rounded-sm border border-border" />
            sin predios
          </span>
        </>
      )}
    >
      <div className="flex w-full flex-col gap-2 sm:w-64">
        <Label htmlFor="servicio-mapa">Servicio</Label>
        <Select value={String(servicio)} onValueChange={(v) => setServicio(indiceServicio.parse(v))}>
          <SelectTrigger id="servicio-mapa" className="w-full">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {servicios.map((s, i) => <SelectItem key={s} value={String(i)}>{s}</SelectItem>)}
          </SelectContent>
        </Select>
      </div>
    </MapaTematicoColonias>
  )
}
