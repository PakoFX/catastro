import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Fragment, useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { DescargasReporte } from '@/components/estadisticas/DescargasReporte'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableFooter, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getEstadisticasRecaudacionCsvUrl, getEstadisticasRecaudacionPdfUrl, getEstadisticasRecaudacionQueryOptions } from '@/lib/api/endpoints/estadisticas/estadisticas'
import { EstadisticasRecaudacionParams } from '@/lib/api/modelos/estadisticasRecaudacionParams.zod'
import { formatoPesos } from '@/lib/formato'

const METODOS: Record<string, string> = { card: 'Tarjeta', bank_account: 'Transferencia SPEI', store: 'Pago en tienda' }
const CAMPOS = [['desde', 'Desde'], ['hasta', 'Hasta']] as const
const rangoMeses = EstadisticasRecaudacionParams.required()
  .refine(({ desde }) => desde >= '0001-01', { path: ['desde'], message: 'Elige el mes inicial.' })
  .refine(({ hasta }) => hasta >= '0001-01', { path: ['hasta'], message: 'Elige el mes final.' })
  .refine(({ desde, hasta }) => desde <= hasta, { path: ['hasta'], message: 'Debe ser igual o posterior al mes inicial.' })
type RangoMeses = z.infer<typeof rangoMeses>

export function ReporteRecaudacion() {
  const [rango, setRango] = useState<RangoMeses>()
  const consulta = useQuery(getEstadisticasRecaudacionQueryOptions(rango, { query: { placeholderData: keepPreviousData } }))
  const reporte = consulta.data?.data
  const periodoVisible = reporte ? { desde: reporte.desde, hasta: reporte.hasta } : rango

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <EncabezadoPagina titulo="Recaudación mensual">
        <DescargasReporte csv={getEstadisticasRecaudacionCsvUrl(periodoVisible)} pdf={getEstadisticasRecaudacionPdfUrl(periodoVisible)} />
      </EncabezadoPagina>
      <FiltroMeses valores={rango ?? periodoVisible} onAplicar={setRango} />
      <section className="flex flex-col gap-3" aria-labelledby="recaudacion-meses" aria-busy={consulta.isFetching}>
        <h2 id="recaudacion-meses" className="text-sh1">Pagos confirmados por mes y método</h2>
        <MarcoTabla>
          <Table contenedor={{ tabIndex: 0, role: 'region', 'aria-labelledby': 'recaudacion-meses' }}>
            <TableHeader>
              <TableRow>
                <TableHead>Mes</TableHead>
                <TableHead>Método</TableHead>
                <TableHead className="text-right">Pagos</TableHead>
                <TableHead className="text-right">Monto</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {consulta.isPending ? <FilasCargando columnas={4} /> : null}
              {consulta.isError ? <FilaMensaje columnas={4}><span role="alert">No se pudo cargar la recaudación.</span></FilaMensaje> : null}
              {reporte?.meses.length === 0 ? <FilaMensaje columnas={4}>No hay pagos confirmados en el periodo.</FilaMensaje> : null}
              {reporte?.meses.map((mes) => (
                <Fragment key={mes.mes}>
                  {mes.metodos.map((fila) => (
                    <TableRow key={fila.metodo}>
                      <TableCell>{mes.mes}</TableCell>
                      <TableCell>{METODOS[fila.metodo] ?? fila.metodo}</TableCell>
                      <TableCell className="text-right tabular-nums">{fila.pagos.toLocaleString('es-MX')}</TableCell>
                      <TableCell className="text-right tabular-nums">{formatoPesos(fila.monto)}</TableCell>
                    </TableRow>
                  ))}
                  <TableRow className="font-semibold">
                    <TableCell>{mes.mes}</TableCell>
                    <TableCell>Subtotal del mes</TableCell>
                    <TableCell className="text-right tabular-nums">{mes.pagos.toLocaleString('es-MX')}</TableCell>
                    <TableCell className="text-right tabular-nums">{formatoPesos(mes.monto)}</TableCell>
                  </TableRow>
                </Fragment>
              ))}
            </TableBody>
            {reporte && (
              <TableFooter>
                <TableRow>
                  <TableCell colSpan={2}>Total del periodo</TableCell>
                  <TableCell className="text-right tabular-nums">{reporte.total_pagos.toLocaleString('es-MX')}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatoPesos(reporte.monto_total)}</TableCell>
                </TableRow>
              </TableFooter>
            )}
          </Table>
        </MarcoTabla>
      </section>
    </div>
  )
}

function FiltroMeses({ valores, onAplicar }: { valores?: RangoMeses; onAplicar: (rango: RangoMeses) => void }) {
  const form = useForm({
    resolver: zodResolver(rangoMeses, { error: () => 'Elige un mes válido.' }),
    mode: 'onTouched',
    values: valores ?? { desde: '', hasta: '' },
    resetOptions: { keepDirtyValues: true },
  })

  return (
    <Form {...form}>
      <form className="grid gap-x-4 sm:grid-cols-[repeat(2,minmax(0,11rem))_auto] sm:items-start sm:justify-start" noValidate onSubmit={form.handleSubmit((meses) => {
        form.reset(meses)
        onAplicar(meses)
      })}>
        {CAMPOS.map(([name, etiqueta]) => (
          <FormField key={name} name={name} control={form.control} render={({ field }) => (
            <FormItem>
              <FormLabel>{etiqueta}</FormLabel>
              <FormControl><Input type="month" min="0001-01" {...field} /></FormControl>
              <FormMessage />
            </FormItem>
          )} />
        ))}
        <Button type="submit" className="sm:mt-5">Aplicar periodo</Button>
      </form>
    </Form>
  )
}
