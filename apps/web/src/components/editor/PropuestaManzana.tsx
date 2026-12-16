import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState, type ComponentProps } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { CampoSugerido } from '@/components/editor/CampoSugerido'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { getPropuestasValorQueryKey } from '@/lib/api/endpoints/administracion/administracion'
import { getRegionesManzanaOtQueryOptions, useProponerManzanaOt } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudManzanaOt, type DetalleOrdenOutput } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'
import type { Vertice } from '@/lib/ordenes'
import { centroDe, distanciaRegion, etiquetaRegion, numeroManzana, numerosLibres } from '@/lib/regiones'

const esquema = z.object({
  objetivo: z.string().min(1, 'Elige una región'),
  numero: z.string().regex(/^[0-9]{1,3}$/, 'Elige un número de manzana').refine((n) => Number(n) >= 1, 'Elige un número de manzana'),
  motivo: z.string().trim().min(5, 'Al menos 5 caracteres').max(2000, 'Máximo 2000 caracteres'),
})
type Valores = z.infer<typeof esquema>

/**
 * PAK-19 / #490: el Gestor propone la manzana que falta. La región llega elegida (la que contiene al lote, o la más
 * cercana) y el número, el siguiente libre de esa región; las dos cosas se pueden cambiar.
 */
export function PropuestaManzana({ id, lote, poligono, onCancelar, onEnviada, onRegion }: {
  id: number
  lote: Vertice[]
  poligono: Vertice[]
  onCancelar: () => void
  onEnviada: (orden: DetalleOrdenOutput) => Promise<void>
  /** La región elegida, para dibujar su contorno en el mapa mientras se traza. */
  onRegion?: (region: number | undefined) => void
}) {
  const queryClient = useQueryClient()
  const [abierto, setAbierto] = useState(false)
  const centro = centroDe(lote)
  const consulta = useQuery({ ...getRegionesManzanaOtQueryOptions(id, centro ?? { lon: 0, lat: 0 }), enabled: !!centro })
  const regiones = consulta.data?.data ?? []
  const proponer = useProponerManzanaOt()

  const form = useForm<Valores>({
    resolver: zodResolver(esquema),
    defaultValues: { objetivo: '', numero: '', motivo: '' },
  })
  const [objetivo, numero] = useWatch({ control: form.control, name: ['objetivo', 'numero'] })
  const sugerida = regiones[0]
  const elegida = regiones.find((r) => String(r.id) === objetivo) ?? sugerida
  const siguiente = elegida?.siguiente_numero

  // El contorno de la región elegida (o la sugerida) se dibuja en el mapa.
  useEffect(() => onRegion?.(elegida?.id), [elegida?.id, onRegion])
  // Si la región nueva ya usa el número elegido a mano, se borra para que se elija otro.
  useEffect(() => {
    if (numero && elegida?.ocupados.includes(Number(numero))) form.setValue('numero', '')
  }, [elegida, numero, form])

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
        Traza el perímetro de la manzana alrededor del lote punteado, sin salirte de la línea roja punteada: es el límite de la
        región. El Director decide la propuesta en Zonas y valores.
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
                <CampoSugerido
                  control={form.control}
                  name="objetivo"
                  titulo="Región"
                  sugerida={sugerida && { valor: String(sugerida.id), etiqueta: etiquetaRegion(sugerida) }}
                  otra="Otra región"
                  opciones={regiones.map((r) => ({ valor: String(r.id), etiqueta: r.nombre, detalle: distanciaRegion(r) }))}
                  buscar="Buscar región, p. ej. 02-28 o 182-2"
                />
                <CampoSugerido
                  control={form.control}
                  name="numero"
                  titulo="Número de manzana"
                  sugerida={siguiente != null ? { valor: String(siguiente), etiqueta: `${numeroManzana(siguiente)} · siguiente libre` } : undefined}
                  otra="Otra manzana"
                  opciones={numerosLibres(elegida?.ocupados ?? []).map((n) => ({ valor: String(n), etiqueta: numeroManzana(n) }))}
                  buscar="Buscar número libre, p. ej. 27"
                />
                <Campo control={form.control} name="motivo" etiqueta="Motivo">
                  {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
                </Campo>
                <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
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
