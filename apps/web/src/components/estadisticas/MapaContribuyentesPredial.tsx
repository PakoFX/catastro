import { z } from 'zod'

import { MapaTematicoColonias } from '@/components/estadisticas/MapaTematicoColonias'
import type { EstadisticasContribuyentesPredial } from '@/lib/api/modelos'
import { formatoPesos } from '@/lib/formato'

const montoEnCentavos = z.string().regex(/^\d+(?:\.\d{1,2})?$/).transform((monto) => {
  const [pesos, centavos = ''] = monto.split('.')
  return BigInt(pesos + centavos.padEnd(2, '0'))
})

export function MapaContribuyentesPredial({ colonias, etiquetaGrupo, esAlCorriente }: {
  colonias?: EstadisticasContribuyentesPredial['colonias']
  etiquetaGrupo: string
  esAlCorriente: boolean
}) {
  const datos = []
  let maxCentavos = 0n
  let maxContribuyentes = 0
  let etiquetaMaximo = esAlCorriente ? '0 contribuyentes' : formatoPesos('0')

  for (const c of colonias ?? []) {
    if (c.colonia_id == null) continue
    const monto = montoEnCentavos.safeParse(c.monto_adeudado)
    const centavos = monto.success ? monto.data : 0n
    const etiqueta = `${c.contribuyentes.toLocaleString('es-MX')} contribuyentes · ${c.predios.toLocaleString('es-MX')} predios · ${formatoPesos(c.monto_adeudado)}`
    datos.push({ id: c.colonia_id, centavos, contribuyentes: c.contribuyentes, etiqueta })
    if (centavos > maxCentavos) maxCentavos = centavos
    if (c.contribuyentes > maxContribuyentes) maxContribuyentes = c.contribuyentes
  }

  const porCantidad = esAlCorriente || maxCentavos === 0n
  if (porCantidad) {
    etiquetaMaximo = `${maxContribuyentes.toLocaleString('es-MX')} contribuyentes`
  } else {
    etiquetaMaximo = formatoPesos(`${maxCentavos / 100n}.${String(maxCentavos % 100n).padStart(2, '0')}`)
  }

  const valores = new Map(datos.map(({ id, centavos, contribuyentes, etiqueta }) => {
    const intensidad = porCantidad
      ? (maxContribuyentes === 0 ? 0 : Math.round((contribuyentes * 10_000) / maxContribuyentes) / 100)
      : Number(centavos * 10_000n / maxCentavos) / 100
    return [id, { intensidad, etiqueta }]
  }))

  return (
    <MapaTematicoColonias
      titulo={`Mapa por colonia · ${etiquetaGrupo}`}
      descripcion={`Mapa de colonias para el grupo ${etiquetaGrupo.toLowerCase()}. La tabla de contribuyentes tiene el detalle.`}
      valores={valores}
      sinDatos="Sin contribuyentes en este grupo"
      leyenda={(
        <>
          <span>{porCantidad ? '0 contribuyentes' : formatoPesos('0')}</span>
          <span className="h-3 w-24 rounded-sm bg-linear-to-r from-primary/10 to-primary/75 sm:w-48" />
          <span>{etiquetaMaximo}</span>
          <span className="inline-block size-3 rounded-sm border border-border" />
          <span>Sin datos</span>
        </>
      )}
    />
  )
}
