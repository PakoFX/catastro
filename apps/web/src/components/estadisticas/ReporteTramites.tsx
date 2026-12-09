import { useQuery } from '@tanstack/react-query'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Indicador } from '@/components/datos/Indicador'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { DescargasReporte } from '@/components/estadisticas/DescargasReporte'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getEstadisticasTramitesCsvUrl, getEstadisticasTramitesPdfUrl, getEstadisticasTramitesQueryOptions } from '@/lib/api/endpoints/estadisticas/estadisticas'
import { estadoTramite, TIPOS_TRAMITE } from '@/lib/tramites'

const formatoDias = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 2 })
const dias = (valor: number | null) => valor === null ? 'Sin datos' : formatoDias.format(valor)

export function ReporteTramites() {
  const consulta = useQuery(getEstadisticasTramitesQueryOptions())
  const reporte = consulta.data?.data
  const sinValor = consulta.isError ? '—' : undefined

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <EncabezadoPagina titulo="Trámites y tiempos de atención">
        <DescargasReporte csv={getEstadisticasTramitesCsvUrl()} pdf={getEstadisticasTramitesPdfUrl()} />
      </EncabezadoPagina>
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <Indicador titulo="Total de trámites" valor={reporte?.total_tramites ?? sinValor} />
        <Indicador titulo="Terminados con tiempo registrado" valor={reporte?.terminados_con_tiempo ?? sinValor} />
        <Indicador titulo="Mediana de atención (días)" valor={reporte ? dias(reporte.mediana_dias) : sinValor} />
        <Indicador titulo="Promedio de atención (días)" valor={reporte ? dias(reporte.promedio_dias) : sinValor} />
      </div>
      <section className="flex flex-col gap-3" aria-labelledby="tramites-desglose">
        <h2 id="tramites-desglose" className="text-sh1">Trámites por tipo y estado</h2>
        <MarcoTabla>
          <Table contenedor={{ tabIndex: 0, role: 'region', 'aria-labelledby': 'tramites-desglose' }}>
            <TableHeader>
              <TableRow>
                <TableHead>Tipo</TableHead>
                <TableHead>Estado</TableHead>
                <TableHead className="text-right">Trámites</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {consulta.isPending ? <FilasCargando columnas={3} /> : null}
              {consulta.isError ? <FilaMensaje columnas={3}><span role="alert">No se pudieron cargar los trámites.</span></FilaMensaje> : null}
              {reporte?.desglose.length === 0 ? <FilaMensaje columnas={3}>No hay trámites para mostrar.</FilaMensaje> : null}
              {reporte?.desglose.map((fila) => (
                <TableRow key={`${fila.tipo}/${fila.estado}`}>
                  <TableCell>{TIPOS_TRAMITE[fila.tipo] ?? fila.tipo}</TableCell>
                  <TableCell>{estadoTramite(fila.estado).etiqueta}</TableCell>
                  <TableCell className="text-right tabular-nums">{fila.tramites.toLocaleString('es-MX')}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </MarcoTabla>
      </section>
    </div>
  )
}
