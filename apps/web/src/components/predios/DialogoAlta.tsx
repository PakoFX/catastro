import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { type Control, useForm, useWatch } from 'react-hook-form'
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
import { useCallesCercanas, useColonias } from '@/lib/api/endpoints/mapa/mapa'
import { useSolicitarAlta } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudAlta } from '@/lib/api/modelos/solicitudAlta.zod'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'
import { OPCIONES_TERRENO } from '@/lib/terreno'

const [[oeste, sur], [este, norte]] = LIMITES.maxBounds
const SIN_DECLARAR = 'sin_declarar'
const SIN_CALLE = 'sin_calle'
const idCalle = z.number().int().nullable()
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
  entre_1: idCalle,
  entre_2: idCalle,
}).refine(({ calle_id: c, entre_1: a, entre_2: b }) => new Set([c, a, b].filter((x) => x != null)).size === [c, a, b].filter((x) => x != null).length,
  { path: ['entre_2'], message: 'Elige calles distintas' })

/** RF-MOV-01: el ciudadano pide el alta de un predio que aún no aparece en el padrón. */
export function DialogoAlta({ onSolicitado }: { onSolicitado: (t: DetalleTramiteOutput) => void }) {
  const [abierto, setAbierto] = useState(false)
  const alta = useSolicitarAlta()
  const colonias = useColonias({ query: { enabled: abierto } })
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { tipo_predio: 'urbano' as const, superficie_m2: '', domicilio: '', colonia_id: null, punto: null, terreno: SIN_DECLARAR, calle_id: null, entre_1: null, entre_2: null },
  })
  const coloniaId = useWatch({ control: form.control, name: 'colonia_id' })
  const opciones = colonias.data?.data ?? []
  const colonia = opciones.find(({ id }) => id === coloniaId)
  const punto = useWatch({ control: form.control, name: 'punto' })

  async function enviar({ punto, terreno, entre_1, entre_2, ...datos }: z.output<typeof esquema>) {
    const entre = [entre_1, entre_2].filter((c) => c != null)
    try {
      const { data } = await alta.mutateAsync({
        data: {
          ...datos,
          punto: punto ?? undefined,
          terreno: terreno === SIN_DECLARAR ? undefined : terreno,
          entre_calles: entre.length > 0 ? entre : undefined,
        },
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
                    <SelectorPunto
                      value={field.value}
                      onChange={(p) => {
                        field.onChange(p)
                        // Las calles sugeridas dependen del punto: al moverlo se vuelven a elegir.
                        for (const campo of ['calle_id', 'entre_1', 'entre_2'] as const) form.setValue(campo, null)
                      }}
                      caja={colonia?.bbox}
                    />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <CallesDelPunto control={form.control} punto={punto} />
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

type FormularioAlta = z.input<typeof esquema>

/**
 * #506: con el punto marcado, las calles del mapa a 400 m o menos, de la más cercana a la más lejana. La calle es la
 * del catálogo; si no aparece, el domicilio queda como referencia. Las «entre calles» son opcionales.
 */
function CallesDelPunto({ control, punto }: { control: Control<FormularioAlta>; punto: FormularioAlta['punto'] }) {
  const calles = useCallesCercanas(
    { lng: punto?.[0] ?? 0, lat: punto?.[1] ?? 0 },
    { query: { enabled: punto != null, staleTime: Infinity } },
  )
  if (punto == null) {
    return <p className="text-sd text-muted-foreground">Marca tu terreno en el mapa para elegir tu calle y entre qué calles está.</p>
  }
  if (calles.isPending) return <p role="status" className="text-sd text-muted-foreground">Buscando las calles cercanas…</p>
  const lista = calles.data?.data ?? []
  if (calles.isError || lista.length === 0) {
    return <p className="text-sd text-muted-foreground">No encontramos calles del mapa cerca de ese punto; tu domicilio queda como referencia.</p>
  }
  const opciones = lista.map((c) => ({ valor: String(c.id), etiqueta: `${c.nombre} · a ${c.distancia_m} m` }))
  const campo = (name: 'calle_id' | 'entre_1' | 'entre_2', etiqueta: string, ninguna: string, descripcion?: string) => (
    <FormField
      control={control}
      name={name}
      render={({ field }) => (
        <FormItem>
          <FormLabel>{etiqueta}</FormLabel>
          <Select value={field.value == null ? SIN_CALLE : String(field.value)} onValueChange={(v) => field.onChange(v === SIN_CALLE ? null : Number(v))}>
            <FormControl>
              <SelectTrigger ref={field.ref} onBlur={field.onBlur} className="w-full">
                <SelectValue />
              </SelectTrigger>
            </FormControl>
            <SelectContent>
              <SelectItem value={SIN_CALLE}>{ninguna}</SelectItem>
              {opciones.map(({ valor, etiqueta: e }) => <SelectItem key={valor} value={valor}>{e}</SelectItem>)}
            </SelectContent>
          </Select>
          {descripcion && <FormDescription>{descripcion}</FormDescription>}
          <FormMessage />
        </FormItem>
      )}
    />
  )
  return (
    <>
      {campo('calle_id', 'Tu calle, según el mapa', 'No aparece: uso la que escribí',
        'Si tu calle no está en la lista, lo que escribiste en «Calle y número» queda como referencia para el Gestor.')}
      <div className="grid gap-2 sm:grid-cols-2">
        {campo('entre_1', 'Entre la calle (opcional)', 'Sin especificar')}
        {campo('entre_2', 'Y la calle (opcional)', 'Sin especificar')}
      </div>
    </>
  )
}
