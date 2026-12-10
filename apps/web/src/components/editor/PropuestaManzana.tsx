import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState, type ComponentProps } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { CampoNumeroManzana } from '@/components/editor/CampoNumeroManzana'
import { CampoRegion } from '@/components/editor/CampoRegion'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { getPropuestasValorQueryKey } from '@/lib/api/endpoints/administracion/administracion'
import { getRegionesManzanaOtQueryOptions, useProponerManzanaOt } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudManzanaOt, type DetalleOrdenOutput } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'
import type { Vertice } from '@/lib/ordenes'
import { centroDe } from '@/lib/regiones'

const esquema = z.object({
  objetivo: z.string().min(1, 'Elige una región'),
  modo: z.enum(['siguiente', 'manual']),
  numero: z.string().trim().regex(/^[0-9]{1,3}$/, 'Escribe un número de 1 a 999').refine((n) => Number(n) >= 1, 'Escribe un número de 1 a 999'),
  motivo: z.string().trim().min(5, 'Al menos 5 caracteres').max(2000, 'Máximo 2000 caracteres'),
})
type Valores = z.infer<typeof esquema>

/**
 * PAK-19 / #490: el Gestor propone la manzana que falta. La región llega elegida (la que contiene al lote, o la más
 * cercana) y el número, el siguiente libre de esa región; las dos cosas se pueden cambiar.
 */
export function PropuestaManzana({ id, lote, poligono, onCancelar, onEnviada }: {
  id: number
  lote: Vertice[]
  poligono: Vertice[]
  onCancelar: () => void
  onEnviada: (orden: DetalleOrdenOutput) => Promise<void>
}) {
  const queryClient = useQueryClient()
  const [abierto, setAbierto] = useState(false)
  const centro = centroDe(lote)
  const consulta = useQuery({ ...getRegionesManzanaOtQueryOptions(id, centro ?? { lon: 0, lat: 0 }), enabled: !!centro })
  const regiones = consulta.data?.data ?? []
  const proponer = useProponerManzanaOt()

  const form = useForm<Valores>({
    resolver: zodResolver(esquema),
    defaultValues: { objetivo: '', modo: 'siguiente', numero: '', motivo: '' },
  })
  const [objetivo, modo] = useWatch({ control: form.control, name: ['objetivo', 'modo'] })
  const elegida = regiones.find((r) => String(r.id) === objetivo)

  // La más cercana llega elegida en cuanto hay regiones.
  useEffect(() => {
    if (!form.getValues('objetivo') && regiones[0]) form.setValue('objetivo', String(regiones[0].id))
  }, [regiones, form])
  // En automático, el número es el siguiente libre de la región elegida.
  useEffect(() => {
    if (modo === 'siguiente') form.setValue('numero', elegida?.siguiente_numero != null ? String(elegida.siguiente_numero) : '', { shouldValidate: form.formState.isSubmitted })
  }, [modo, elegida, form])

  const enviar = async (v: Valores) => {
    try {
      const data = SolicitudManzanaOt.parse({ objetivo: Number(v.objetivo), numero: Number(v.numero), lote, poligono, motivo: v.motivo })
      const r = await proponer.mutateAsync({ id, data })
      await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
      setAbierto(false)
      await onEnviada(r.data)
      toast.success('Manzana propuesta al Director')
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <div className="flex flex-col gap-2">
      <p className="text-sd text-muted-foreground">
        Traza el perímetro de la manzana alrededor del lote punteado. El Director decide la propuesta en Zonas y valores.
      </p>
      <div className="flex flex-wrap gap-2">
        <Dialog
          open={abierto}
          onOpenChange={(o) => {
            setAbierto(o)
            if (o) form.clearErrors()
          }}
        >
          <DialogTrigger asChild>
            <Button disabled={poligono.length < 3 || regiones.length === 0}>Enviar propuesta</Button>
          </DialogTrigger>
          <DialogContent className="max-h-[90dvh] overflow-y-auto">
            <DialogHeader>
              <DialogTitle>Proponer manzana nueva</DialogTitle>
              <DialogDescription>El lote quedará guardado en la orden mientras se revisa la propuesta.</DialogDescription>
            </DialogHeader>
            <Form {...form}>
              <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
                <ErrorFormulario mensaje={form.formState.errors.root?.message} />
                <CampoRegion control={form.control} name="objetivo" regiones={regiones} />
                <CampoNumeroManzana control={form.control} modo="modo" numero="numero" siguiente={elegida?.siguiente_numero} />
                <Campo control={form.control} name="motivo" etiqueta="Motivo">
                  {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
                </Campo>
                <DialogFooter>
                  <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                    Cancelar
                  </Button>
                  <Button type="submit" disabled={form.formState.isSubmitting}>
                    Enviar propuesta
                  </Button>
                </DialogFooter>
              </form>
            </Form>
          </DialogContent>
        </Dialog>
        <Button variant="ghost" onClick={onCancelar}>Volver al lote</Button>
      </div>
      <p role="status" className="min-h-5 text-sd text-muted-foreground">
        {consulta.isPending && centro ? 'Cargando regiones…' : consulta.isError ? 'No se pudieron cargar las regiones.' : regiones.length === 0 ? 'No hay regiones disponibles.' : ''}
      </p>
    </div>
  )
}
