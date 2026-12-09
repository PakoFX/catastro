import { useQuery } from '@tanstack/react-query'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Indicador } from '@/components/datos/Indicador'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { DescargasReporte } from '@/components/estadisticas/DescargasReporte'
import { MapaAdeudo } from '@/components/estadisticas/MapaAdeudo'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getEstadisticasAdeudoCsvUrl, getEstadisticasAdeudoPdfUrl, getEstadisticasAdeudoQueryOptions } from '@/lib/api/endpoints/estadisticas/estadisticas'
import { formatoPesos } from '@/lib/formato'

export function ReporteAdeudo() {
  const consulta = useQuery(getEstadisticasAdeudoQueryOptions())
  const reporte = consulta.data?.data

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <EncabezadoPagina titulo="Adeudo predial">
        <DescargasReporte csv={getEstadisticasAdeudoCsvUrl()} pdf={getEstadisticasAdeudoPdfUrl()} />
      </EncabezadoPagina>
      <div className="grid gap-4 sm:grid-cols-2">
        <Indicador titulo="Monto adeudado" valor={reporte ? formatoPesos(reporte.monto_adeudado) : consulta.isError ? '—' : undefined} />
        <Indicador titulo="Predios con adeudo" valor={reporte?.predios_con_adeudo ?? (consulta.isError ? '—' : undefined)} />
      </div>
      <MapaAdeudo colonias={reporte?.colonias} />
      <section className="flex flex-col gap-3" aria-labelledby="adeudo-colonias">
        <h2 id="adeudo-colonias" className="text-sh1">Adeudo por colonia</h2>
        <MarcoTabla>
          <Table contenedor={{ tabIndex: 0, role: 'region', 'aria-labelledby': 'adeudo-colonias' }}>
            <TableHeader>
              <TableRow>
                <TableHead>Colonia</TableHead>
                <TableHead className="text-right">Predios con adeudo</TableHead>
                <TableHead className="text-right">Predios totales</TableHead>
                <TableHead className="text-right">Monto adeudado</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {consulta.isPending ? <FilasCargando columnas={4} /> : null}
              {consulta.isError ? <FilaMensaje columnas={4}><span role="alert">No se pudo cargar el adeudo.</span></FilaMensaje> : null}
              {reporte?.colonias.length === 0 ? <FilaMensaje columnas={4}>No hay predios para mostrar.</FilaMensaje> : null}
              {reporte?.colonias.map((c) => (
                <TableRow key={c.colonia_id ?? 'sin-colonia'}>
                  <TableCell>{c.colonia}</TableCell>
                  <TableCell className="text-right tabular-nums">{c.predios_con_adeudo.toLocaleString('es-MX')}</TableCell>
                  <TableCell className="text-right tabular-nums">{c.predios_totales.toLocaleString('es-MX')}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatoPesos(c.monto_adeudado)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </MarcoTabla>
      </section>
    </div>
  )
}
