import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Indicador } from '@/components/datos/Indicador'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { DescargasReporte } from '@/components/estadisticas/DescargasReporte'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getEstadisticasTramitesCsvUrl, getEstadisticasTramitesPdfUrl, getEstadisticasTramitesQueryOptions } from '@/lib/api/endpoints/estadisticas/estadisticas'
import { estadoTramite, TIPOS_TRAMITE } from '@/lib/tramites'

// #653: RF-EST-06 pide un rango de fechas de solicitud. Las dos son opcionales; vacías = sin límite.
const CAMPOS = [['desde', 'Solicitados desde'], ['hasta', 'Hasta']] as const
const fecha = z.union([z.literal(''), z.iso.date({ error: 'Escribe una fecha válida.' })])
const rangoFechas = z.object({ desde: fecha, hasta: fecha })
  .refine(({ desde, hasta }) => !desde || !hasta || desde <= hasta, { path: ['hasta'], message: 'Debe ser igual o posterior a la fecha inicial.' })
type RangoFechas = z.infer<typeof rangoFechas>
const sinVacios = ({ desde, hasta }: RangoFechas) => ({ desde: desde || undefined, hasta: hasta || undefined })

const formatoDias = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 2 })
const dias = (valor: number | null) => valor === null ? 'Sin datos' : formatoDias.format(valor)

export function ReporteTramites() {
  const [rango, setRango] = useState<RangoFechas>({ desde: '', hasta: '' })
  const parametros = sinVacios(rango)
  const consulta = useQuery(getEstadisticasTramitesQueryOptions(parametros, { query: { placeholderData: keepPreviousData } }))
  const reporte = consulta.data?.data
  const sinValor = consulta.isError ? '—' : undefined

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <EncabezadoPagina titulo="Trámites y tiempos de atención">
        <DescargasReporte csv={getEstadisticasTramitesCsvUrl(parametros)} pdf={getEstadisticasTramitesPdfUrl(parametros)} />
      </EncabezadoPagina>
      <FiltroFechas valores={rango} onAplicar={setRango} />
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
              {consulta.isError ? <FilaMensaje columnas={3} error>No se pudieron cargar los trámites.</FilaMensaje> : null}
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

function FiltroFechas({ valores, onAplicar }: { valores: RangoFechas; onAplicar: (rango: RangoFechas) => void }) {
  const form = useForm({ resolver: zodResolver(rangoFechas), mode: 'onTouched', values: valores })

  return (
    <Form {...form}>
      <form
        className="grid gap-x-4 sm:grid-cols-[repeat(2,minmax(0,11rem))_auto_auto] sm:items-start sm:justify-start"
        noValidate
        onSubmit={form.handleSubmit(onAplicar)}
      >
        {CAMPOS.map(([name, etiqueta]) => (
          <FormField key={name} name={name} control={form.control} render={({ field }) => (
            <FormItem>
              <FormLabel>{etiqueta}</FormLabel>
              <FormControl><Input type="date" min="2000-01-01" {...field} /></FormControl>
              <FormMessage />
            </FormItem>
          )} />
        ))}
        <Button type="submit" className="sm:mt-5">Aplicar fechas</Button>
        {(valores.desde || valores.hasta) && (
          <Button type="button" variant="ghost" className="sm:mt-5" onClick={() => onAplicar({ desde: '', hasta: '' })}>
            Quitar fechas
          </Button>
        )}
      </form>
    </Form>
  )
}
