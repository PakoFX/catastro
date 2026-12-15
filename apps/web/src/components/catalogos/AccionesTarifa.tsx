import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { CalendarX2, History, Pencil, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { DialogoTarifa } from '@/components/catalogos/DialogoTarifa'
import { Chip } from '@/components/datos/Chip'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarTarifasQueryOptions, useCancelarTarifa, useCerrarTarifa, useEditarTarifa } from '@/lib/api/endpoints/administracion/administracion'
import type { ConceptoTarifaFila } from '@/lib/api/modelos/conceptoTarifaFila.zod'
import type { TarifaFila } from '@/lib/api/modelos/tarifaFila.zod'
import { formatoPesos } from '@/lib/formato'
import { aplicarErrorApi } from '@/lib/formulario'

const hoy = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })

export const diaTarifa = (f?: string | null) => (f ? new Date(`${f}T12:00:00`).toLocaleDateString('es-MX', { dateStyle: 'medium' }) : 'Sin fin')

/**
 * #860: lo que se hace con un concepto. Cambiar el precio publica una versión nueva; el historial solo se consulta; el
 * cambio programado se corrige o se cancela; retirar el concepto (dejarlo sin precio) pide confirmarlo.
 */
export function AccionesConcepto({ concepto, onHecho }: { concepto: ConceptoTarifaFila; onHecho: (mensaje: string) => void }) {
  const cancelar = useCancelarTarifa()
  const { programada, vigente } = concepto
  // La versión sin fin es la última del concepto: ponerle fin lo retira.
  const abierta = [programada, vigente].find((t) => t && t.vigencia_hasta == null) ?? undefined
  return (
    <div className="flex items-center justify-end gap-1">
      <DialogoTarifa fijo={concepto} onHecho={() => onHecho('Precio nuevo publicado')} />
      <DialogoHistorial concepto={concepto} />
      {programada && (
        <>
          <DialogoEditarTarifa key={programada.id} tarifa={programada} onHecho={() => onHecho('Cambio programado corregido')} />
          <DialogoMotivo
            disparador={
              <Button variant="ghost" size="icon" aria-label={`Cancelar el cambio programado de ${concepto.concepto}`} title="Cancelar el cambio programado" className="text-destructive">
                <Trash2 aria-hidden />
              </Button>
            }
            titulo="Cancelar el cambio programado"
            descripcion={`El cambio de «${concepto.concepto}» a ${formatoPesos(programada.monto)} todavía no entra en vigor. Se borra y el precio de antes sigue sin fin.`}
            confirmar="Cancelar cambio"
            accion={() => cancelar.mutateAsync({ id: programada.id }).then(() => onHecho('Cambio programado cancelado'))}
          />
        </>
      )}
      {abierta && <DialogoFinTarifa key={abierta.id} tarifa={abierta} onHecho={() => onHecho('El concepto se retira en la fecha elegida')} />}
    </div>
  )
}

function DialogoHistorial({ concepto }: { concepto: ConceptoTarifaFila }) {
  const [abierto, setAbierto] = useState(false)
  const lista = useQuery({
    ...getListarTarifasQueryOptions({ tipo_tramite: concepto.tipo_tramite, concepto: concepto.concepto, por_pagina: 100 }),
    enabled: abierto,
  })
  const versiones = lista.data?.data.elementos
  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={`Ver el historial de ${concepto.concepto}`} title="Ver historial">
          <History aria-hidden />
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Historial de «{concepto.concepto}»</DialogTitle>
          <DialogDescription>Cada precio que ha tenido, del más nuevo al más viejo. Los recibos de antes conservan el precio de su fecha.</DialogDescription>
        </DialogHeader>
        <Table aria-label={`Historial de ${concepto.concepto}`}>
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead className="text-right">Precio</TableHead>
              <TableHead>Desde</TableHead>
              <TableHead>Hasta</TableHead>
              <TableHead>Estado</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={4} />
            ) : lista.isError ? (
              <FilaMensaje columnas={4} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : (
              versiones?.map((t) => (
                <TableRow key={t.id}>
                  <TableCell className="text-right font-semibold tabular-nums">{formatoPesos(t.monto)}</TableCell>
                  <TableCell>{diaTarifa(t.vigencia_desde)}</TableCell>
                  <TableCell>{diaTarifa(t.vigencia_hasta)}</TableCell>
                  <TableCell>
                    <Chip tono={t.vigente ? 'exito' : t.vigencia_desde > hoy() ? 'info' : 'neutro'} tamano="chico">
                      {t.vigente ? 'Vigente' : t.vigencia_desde > hoy() ? 'Programada' : 'Anterior'}
                    </Chip>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
        <DialogFooter>
          <Button type="button" variant="outline" onClick={() => setAbierto(false)}>Cerrar</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** #860: un cambio programado se corrige en su lugar (precio y fecha), sin crear otra versión. */
function DialogoEditarTarifa({ tarifa, onHecho }: { tarifa: TarifaFila; onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const editar = useEditarTarifa()
  const esquema = z.object({
    monto: z.string().trim().regex(/^\d{1,9}(\.\d{1,2})?$/, 'Monto en pesos, por ejemplo 1015.50'),
    vigente_desde: z.iso.date('Elige la fecha').refine((f) => f >= hoy(), 'No puede empezar en el pasado'),
  })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { monto: tarifa.monto, vigente_desde: tarifa.vigencia_desde } })

  async function enviar(data: z.infer<typeof esquema>) {
    try {
      await editar.mutateAsync({ id: tarifa.id, data })
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    onHecho()
  }

  return (
    <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a && form.reset({ monto: tarifa.monto, vigente_desde: tarifa.vigencia_desde }))}>
      <DialogTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={`Corregir el cambio programado de ${tarifa.concepto}`} title="Corregir el cambio programado">
          <Pencil aria-hidden />
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Corregir el cambio de «{tarifa.concepto}»</DialogTitle>
          <DialogDescription>Todavía no entra en vigor, así que se corrige aquí mismo. El precio de antes se cobra hasta un día antes de la nueva fecha.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <div className="grid gap-x-4 sm:grid-cols-2">
              <Campo control={form.control} name="monto" etiqueta="Precio (MXN)" inputMode="decimal" className="font-mono" />
              <Campo control={form.control} name="vigente_desde" etiqueta="Vigente desde" type="date" />
            </div>
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>Volver</Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>Guardar</Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}

function DialogoFinTarifa({ tarifa, onHecho }: { tarifa: TarifaFila; onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const cerrar = useCerrarTarifa()
  const minimo = tarifa.vigencia_desde > hoy() ? tarifa.vigencia_desde : hoy()
  const esquema = z.object({
    ultimo_dia: z.iso.date('Elige la fecha').refine((f) => f >= minimo, 'Elige hoy o una fecha posterior al inicio de la vigencia'),
    // #860: sin otra versión que lo releve, el concepto se queda sin precio; se confirma a propósito.
    retirar: z.boolean().refine((v) => v, 'Confirma que el concepto se retira'),
  })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { ultimo_dia: minimo, retirar: false } })

  async function enviar(data: z.infer<typeof esquema>) {
    try {
      await cerrar.mutateAsync({ id: tarifa.id, data })
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
    onHecho()
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={`Retirar ${tarifa.concepto}`} title="Retirar el concepto">
          <CalendarX2 aria-hidden />
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Retirar «{tarifa.concepto}»</DialogTitle>
          <DialogDescription>
            Se cobra hasta el día que elijas, incluido. Después el concepto no tiene precio y nadie podrá pagarlo. Para solo cambiar el precio, usa «Cambiar precio».
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <Campo control={form.control} name="ultimo_dia" etiqueta="Último día de cobro" type="date" />
            <FormField
              control={form.control}
              name="retirar"
              render={({ field }) => (
                <FormItem>
                  <div className="flex items-center gap-2">
                    <FormControl>
                      <input type="checkbox" className="size-4 accent-primary" checked={field.value} onChange={(e) => field.onChange(e.target.checked)} onBlur={field.onBlur} />
                    </FormControl>
                    <FormLabel>Entiendo que el concepto se queda sin precio</FormLabel>
                  </div>
                  <FormMessage />
                </FormItem>
              )}
            />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>Volver</Button>
              <Button type="submit" variant="destructive" disabled={form.formState.isSubmitting}>Retirar concepto</Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
