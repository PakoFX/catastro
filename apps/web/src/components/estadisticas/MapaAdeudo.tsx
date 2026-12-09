import { z } from 'zod'

import { MapaTematicoColonias } from '@/components/estadisticas/MapaTematicoColonias'
import type { EstadisticasAdeudo } from '@/lib/api/modelos/estadisticasAdeudo.zod'
import { formatoPesos } from '@/lib/formato'

const montoEnCentavos = z.string().regex(/^\d+(?:\.\d{1,2})?$/).transform((monto) => {
  const [pesos, centavos = ''] = monto.split('.')
  return BigInt(pesos + centavos.padEnd(2, '0'))
})

export function MapaAdeudo({ colonias }: { colonias?: EstadisticasAdeudo['colonias'] }) {
  const montos = []
  let maximo = 0n
  let etiquetaMaximo = formatoPesos('0')
  for (const c of colonias ?? []) {
    if (c.colonia_id == null) continue
    const monto = montoEnCentavos.safeParse(c.monto_adeudado)
    if (!monto.success) continue
    const etiqueta = formatoPesos(c.monto_adeudado)
    montos.push({ id: c.colonia_id, centavos: monto.data, etiqueta })
    if (monto.data > maximo) {
      maximo = monto.data
      etiquetaMaximo = etiqueta
    }
  }

  const valores = new Map(montos.map(({ id, centavos, etiqueta }) => [id, {
    intensidad: maximo === 0n ? 0 : Number(centavos * 10_000n / maximo) / 100,
    etiqueta,
  }]))

  return (
    <MapaTematicoColonias
      titulo="Mapa de adeudo por colonia"
      descripcion="Mapa de colonias según monto adeudado. La tabla de adeudo tiene los mismos datos."
      valores={valores}
      sinDatos="Sin datos de adeudo"
      leyenda={(
        <>
          <span>{formatoPesos('0')}</span>
          <span className="h-3 w-24 rounded-sm bg-linear-to-r from-primary/10 to-primary/75 sm:w-48" />
          <span>{etiquetaMaximo}</span>
          <span className="inline-block size-3 rounded-sm border border-border" />
          <span>Sin datos</span>
        </>
      )}
    />
  )
}
