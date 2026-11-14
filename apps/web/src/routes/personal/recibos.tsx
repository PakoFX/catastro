import { zodResolver } from '@hookform/resolvers/zod'
import { createFileRoute } from '@tanstack/react-router'
import { Upload } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { useCargarConvenio } from '@/lib/api/endpoints/recibos/recibos'
import type { ResultadoConvenioOutput } from '@/lib/api/modelos'
import { SubidaConvenio } from '@/lib/api/modelos/subidaConvenio.zod'
import { aplicarErrorApi } from '@/lib/formulario'

const COLUMNAS = 'cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en'

const esquema = SubidaConvenio.extend({
  proveedor: z.enum(['CFE', 'CMAS'], 'Elige el proveedor'),
  archivo: z
    .instanceof(File, { message: 'Adjunta el archivo CSV' })
    .refine((f) => f.size <= 15 * 1024 * 1024, 'El archivo pasa de 15 MB'),
})

export const Route = createFileRoute('/personal/recibos')({
  head: () => ({ meta: [{ title: 'Recibos por convenio · Backoffice Catastro' }] }),
  component: ConvenioRecibos,
})

/** RF-42: ventanilla carga el archivo de convenio de CFE o CMAS y ve qué filas no entraron. */
function ConvenioRecibos() {
  const cargar = useCargarConvenio()
  const [resultado, setResultado] = useState<ResultadoConvenioOutput>()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { proveedor: 'CFE' as const } })

  async function enviar(v: z.output<typeof esquema>) {
    try {
      const { data } = await cargar.mutateAsync({ data: v })
      setResultado(data)
      toast.success(`Lote ${data.lote}: ${data.aceptados} recibos cargados`)
      form.reset({ proveedor: v.proveedor })
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <div className="flex flex-col gap-6">
      <EncabezadoPagina
        titulo="Recibos por convenio"
        descripcion="Archivo de intercambio de CFE o CMAS. Cada recibo queda con su lote y origen «convenio»; el mismo archivo no se carga dos veces."
      />
      <Panel titulo="Cargar archivo">
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="grid items-start gap-x-4 gap-y-2 md:grid-cols-[14rem_1fr_auto]">
            <div className="md:col-span-3">
              <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            </div>
            <CampoOpciones
              control={form.control}
              name="proveedor"
              etiqueta="Proveedor"
              opciones={[
                { valor: 'CFE', etiqueta: 'CFE · luz' },
                { valor: 'CMAS', etiqueta: 'CMAS · agua' },
              ]}
            />
            <FormField
              control={form.control}
              name="archivo"
              render={({ field: { onChange, value: _v, ...campo } }) => (
                <FormItem>
                  <FormLabel>Archivo CSV (UTF-8)</FormLabel>
                  <FormControl>
                    <input
                      {...campo}
                      type="file"
                      accept=".csv,text/csv"
                      onChange={(e) => onChange(e.target.files?.[0])}
                      className="block h-12 w-full text-sd file:mr-3 file:h-10 file:rounded-md file:border-0 file:bg-secondary file:px-4 file:font-semibold file:text-secondary-foreground"
                    />
                  </FormControl>
                  <FormDescription className="break-all font-mono">{COLUMNAS}</FormDescription>
                  <FormMessage />
                </FormItem>
              )}
            />
            <Button type="submit" className="md:mt-[1.625rem]" disabled={form.formState.isSubmitting}>
              <Upload aria-hidden /> {form.formState.isSubmitting ? 'Cargando…' : 'Cargar'}
            </Button>
          </form>
        </Form>
      </Panel>

      <section aria-labelledby="resultado" className="flex flex-col gap-3">
        <h2 id="resultado" className="text-sh1">
          Filas rechazadas
          {resultado && (
            <span className="ml-2 text-b1 font-normal text-muted-foreground">
              lote {resultado.lote} · {resultado.aceptados} cargadas · {resultado.rechazados.length} rechazadas
            </span>
          )}
        </h2>
        <MarcoTabla>
          <Table>
            <TableHeader>
              <TableRow className="hover:bg-transparent">
                <TableHead className="w-24">Línea</TableHead>
                <TableHead>Motivo</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {!resultado ? (
                <FilaMensaje columnas={2}>Carga un archivo para ver el resultado.</FilaMensaje>
              ) : resultado.rechazados.length === 0 ? (
                <FilaMensaje columnas={2}>Todas las filas se cargaron.</FilaMensaje>
              ) : (
                resultado.rechazados.map((r) => (
                  <TableRow key={r.linea}>
                    <TableCell className="tabular-nums">{r.linea}</TableCell>
                    <TableCell>{r.motivo}</TableCell>
                  </TableRow>
                ))
              )}
            </TableBody>
          </Table>
        </MarcoTabla>
      </section>
    </div>
  )
}
