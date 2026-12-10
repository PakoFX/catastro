import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LIMITES } from '@/components/mapa/estilo'
import { SelectorPunto } from '@/components/mapa/SelectorPunto'
import { SelectorColonia } from '@/components/predios/SelectorColonia'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useColonias } from '@/lib/api/endpoints/mapa/mapa'
import { useSolicitarAlta } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudAlta } from '@/lib/api/modelos/solicitudAlta.zod'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'
import { OPCIONES_TERRENO } from '@/lib/terreno'

const [[oeste, sur], [este, norte]] = LIMITES.maxBounds
const SIN_DECLARAR = 'sin_declarar'
const esquema = SolicitudAlta.extend({
  colonia_id: SolicitudAlta.shape.colonia_id.refine((id) => id != null, 'Elige la colonia'),
  punto: z.tuple([
    z.number().min(oeste, 'Elige un punto dentro del municipio').max(este, 'Elige un punto dentro del municipio'),
    z.number().min(sur, 'Elige un punto dentro del municipio').max(norte, 'Elige un punto dentro del municipio'),
  ]).nullable(),
  terreno: z.enum([SIN_DECLARAR, ...OPCIONES_TERRENO.map(({ valor }) => valor)]),
  tipo_predio: z.enum(['urbano', 'suburbano', 'rural'], 'Elige el tipo de predio'),
  superficie_m2: z
    .string()
    .trim()
    .regex(/^\d{1,8}(\.\d{1,2})?$/, 'Escribe los m² de tu escritura, con hasta 2 decimales')
    .refine((v) => Number(v) > 0, 'La superficie debe ser mayor a cero'),
  domicilio: z.string().trim().min(5, 'Escribe la calle y el número'),
})

/** RF-MOV-01: el ciudadano pide el alta de un predio que aún no aparece en el padrón. */
export function DialogoAlta({ onSolicitado }: { onSolicitado: (t: DetalleTramiteOutput) => void }) {
  const [abierto, setAbierto] = useState(false)
  const alta = useSolicitarAlta()
  const colonias = useColonias({ query: { enabled: abierto } })
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { tipo_predio: 'urbano' as const, superficie_m2: '', domicilio: '', colonia_id: null, punto: null, terreno: SIN_DECLARAR },
  })
  const coloniaId = useWatch({ control: form.control, name: 'colonia_id' })
  const opciones = colonias.data?.data ?? []
  const colonia = opciones.find(({ id }) => id === coloniaId)

  async function enviar({ punto, terreno, ...datos }: z.output<typeof esquema>) {
    try {
      const { data } = await alta.mutateAsync({
        data: { ...datos, punto: punto ?? undefined, terreno: terreno === SIN_DECLARAR ? undefined : terreno },
      })
      setAbierto(false)
      form.reset()
      onSolicitado(data)
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button variant="outline">Agregar predio</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Dar de alta un predio</DialogTitle>
          <DialogDescription>
            Para predios que aún no están en el padrón. Después subes tu INE, la escritura y un croquis; el Gestor los revisa y traza el predio en el mapa.
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <CampoOpciones
              control={form.control}
              name="tipo_predio"
              etiqueta="Tipo de predio"
              opciones={[
                { valor: 'urbano', etiqueta: 'Urbano' },
                { valor: 'suburbano', etiqueta: 'Suburbano' },
                { valor: 'rural', etiqueta: 'Rural' },
              ]}
            />
            <Campo control={form.control} name="superficie_m2" etiqueta="Superficie según la escritura (m²)" inputMode="decimal" autoComplete="off" />
            <Campo control={form.control} name="domicilio" etiqueta="Calle y número" autoComplete="street-address" />
            <FormField
              control={form.control}
              name="colonia_id"
              render={({ field }) => (
                <SelectorColonia
                  colonias={opciones}
                  value={colonia}
                  onChange={field.onChange}
                  onBlur={field.onBlur}
                  ref={field.ref}
                  estado={colonias.isError ? 'No se pudieron cargar las colonias' : colonias.isPending ? 'Cargando colonias…' : undefined}
                />
              )}
            />
            <FormField
              control={form.control}
              name="punto"
              render={({ field }) => (
                <FormItem>
                  <FormDescription>Toca el mapa donde está tu terreno (opcional). Ayuda al Gestor a ubicarlo.</FormDescription>
                  <FormControl>
                    <SelectorPunto value={field.value} onChange={field.onChange} caja={colonia?.bbox} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <FormField
              control={form.control}
              name="terreno"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>¿Qué hay en el terreno? (opcional)</FormLabel>
                  <Select value={field.value} onValueChange={field.onChange}>
                    <FormControl>
                      <SelectTrigger ref={field.ref} onBlur={field.onBlur} className="w-full">
                        <SelectValue />
                      </SelectTrigger>
                    </FormControl>
                    <SelectContent>
                      <SelectItem value={SIN_DECLARAR}>Sin especificar</SelectItem>
                      {OPCIONES_TERRENO.map(({ valor, etiqueta }) => (
                        <SelectItem key={valor} value={valor}>{etiqueta}</SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <FormMessage />
                </FormItem>
              )}
            />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Solicitar alta
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
