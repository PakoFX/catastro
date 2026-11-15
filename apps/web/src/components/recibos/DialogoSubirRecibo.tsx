import { zodResolver } from '@hookform/resolvers/zod'
import { Upload } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { useSubirRecibo } from '@/lib/api/endpoints/recibos/recibos'
import type { ContratoServicioOutput } from '@/lib/api/modelos'
import { SubidaRecibo } from '@/lib/api/modelos/subidaRecibo.zod'
import { aplicarErrorApi } from '@/lib/formulario'

const MAX = 15 * 1024 * 1024
const fecha = z.iso.date('Captura la fecha')
const monto = z.string().trim().regex(/^\d+(\.\d{1,2})?$/, 'Escribe el importe, por ejemplo 689.50')

const esquema = SubidaRecibo.extend({
  contrato: z.string().min(1, 'Elige el servicio'),
  periodo_inicio: fecha,
  periodo_fin: fecha,
  fecha_emision: fecha,
  fecha_limite: fecha,
  consumo: z.string().trim().regex(/^(\d+(\.\d{1,2})?)?$/, 'Solo números, por ejemplo 412').optional(),
  importe: monto,
  estado: z.enum(['pendiente', 'pagado']),
  pagado_en: z.string().optional(),
  archivo: z.instanceof(File, { message: 'Adjunta el PDF o la foto del recibo' }).refine((f) => f.size <= MAX, 'El archivo pasa de 15 MB'),
}).superRefine((v, ctx) => {
  if (v.periodo_fin < v.periodo_inicio) ctx.addIssue({ code: 'custom', path: ['periodo_fin'], message: 'No puede ser anterior al inicio' })
  if (v.fecha_limite < v.fecha_emision) ctx.addIssue({ code: 'custom', path: ['fecha_limite'], message: 'No puede ser anterior a la emisión' })
  if (v.estado === 'pagado' && !v.pagado_en) ctx.addIssue({ code: 'custom', path: ['pagado_en'], message: 'Indica cuándo se pagó' })
})

/** RF-41: el ciudadano sube su recibo de luz o agua con su PDF o foto. */
export function DialogoSubirRecibo({ predio, cuentas, onSubido }: { predio: string; cuentas: ContratoServicioOutput[]; onSubido: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const subir = useSubirRecibo()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: {
      contrato: cuentas[0] ? String(cuentas[0].id) : '',
      periodo_inicio: '',
      periodo_fin: '',
      fecha_emision: '',
      fecha_limite: '',
      consumo: '',
      importe: '',
      estado: 'pendiente' as const,
      pagado_en: '',
    },
  })
  const pagado = form.watch('estado') === 'pagado'

  async function enviar(v: z.output<typeof esquema>) {
    try {
      await subir.mutateAsync({
        uuid: predio,
        data: { ...v, contrato: Number(v.contrato), consumo: v.consumo || null, pagado_en: pagado ? v.pagado_en : null },
      })
      setAbierto(false)
      form.reset()
      onSubido()
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button size="sm" variant="outline" disabled={cuentas.length === 0} title={cuentas.length === 0 ? 'Primero vincula un servicio' : undefined}>
          <Upload aria-hidden /> Subir recibo
        </Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Subir recibo</DialogTitle>
          <DialogDescription>Captura los datos como vienen en tu recibo y adjunta el PDF o una foto legible.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="grid gap-x-4 gap-y-2 sm:grid-cols-2">
            <div className="sm:col-span-2">
              <ErrorFormulario mensaje={form.formState.errors.root?.message} />
              <CampoOpciones
                control={form.control}
                name="contrato"
                etiqueta="Servicio"
                opciones={cuentas.map((c) => ({ valor: String(c.id), etiqueta: `${c.proveedor} · ${c.numero_cuenta}` }))}
              />
            </div>
            <Campo control={form.control} name="periodo_inicio" etiqueta="Inicio del periodo" type="date" />
            <Campo control={form.control} name="periodo_fin" etiqueta="Fin del periodo" type="date" />
            <Campo control={form.control} name="fecha_emision" etiqueta="Fecha de emisión" type="date" />
            <Campo control={form.control} name="fecha_limite" etiqueta="Fecha límite de pago" type="date" />
            <Campo control={form.control} name="importe" etiqueta="Importe" inputMode="decimal" placeholder="689.50" />
            <Campo control={form.control} name="consumo" etiqueta="Consumo (kWh o m³)" opcional inputMode="decimal" />
            <CampoOpciones
              control={form.control}
              name="estado"
              etiqueta="Estado"
              opciones={[
                { valor: 'pendiente', etiqueta: 'Pendiente de pago' },
                { valor: 'pagado', etiqueta: 'Pagado' },
              ]}
            />
            {/* Siempre presente (deshabilitado si no aplica): mostrarlo no mueve el formulario. */}
            <Campo control={form.control} name="pagado_en" etiqueta="Fecha de pago" type="date" disabled={!pagado} />
            <FormField
              control={form.control}
              name="archivo"
              render={({ field: { onChange, value: _v, ...campo } }) => (
                <FormItem className="sm:col-span-2">
                  <FormLabel>Archivo del recibo</FormLabel>
                  <FormControl>
                    <input
                      {...campo}
                      type="file"
                      accept="application/pdf,image/jpeg,image/png"
                      onChange={(e) => onChange(e.target.files?.[0])}
                      className="block w-full text-sd file:mr-3 file:h-10 file:rounded-md file:border-0 file:bg-secondary file:px-4 file:font-semibold file:text-secondary-foreground"
                    />
                  </FormControl>
                  <FormDescription>PDF, JPG o PNG hasta 15 MB.</FormDescription>
                  <FormMessage />
                </FormItem>
              )}
            />
            <DialogFooter className="sm:col-span-2">
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                {form.formState.isSubmitting ? 'Subiendo…' : 'Subir recibo'}
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
