import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useId, type ComponentProps } from 'react'
import { useController, useForm, useWatch, type Control, type FieldPath, type FieldValues } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { CampoSugerido } from '@/components/editor/CampoSugerido'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { getPropuestasValorQueryKey } from '@/lib/api/endpoints/administracion/administracion'
import { SolicitudManzana, type RegionManzanaOutput } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'
import { ZONAS, type Vertice } from '@/lib/ordenes'
import { distanciaRegion, etiquetaRegion, numeroManzana, numerosLibres } from '@/lib/regiones'

const REGIONES = ['existente', 'ampliar', 'nueva'] as const
const TIPOS_ZONA = ['urbana', 'suburbana', 'rural'] as const

const OPCIONES_REGION = [
  { valor: 'existente', etiqueta: 'La manzana cabe en esta región' },
  {
    valor: 'ampliar',
    etiqueta: 'Ampliar esta región para cubrir la manzana',
    ayuda: 'El límite de la región crece para incluir la manzana; el Director lo autoriza junto con la manzana.',
  },
  { valor: 'nueva', etiqueta: 'Proponer una región nueva' },
] as const

const esquema = SolicitudManzana.omit({ poligono: true })
  .extend({
    objetivo: z.string().min(1, 'Elige una región'),
    region: z.enum(REGIONES),
    numero: z.string(),
    tipo_zona: z.union([z.enum(TIPOS_ZONA), z.literal('')]),
    nombre_region: z.string().trim().max(120, 'Máximo 120 caracteres'),
    motivo: z.string().trim().min(5, 'Al menos 5 caracteres').max(2000, 'Máximo 2000 caracteres'),
  })
  .superRefine((v, ctx) => {
    if (v.region !== 'nueva') {
      if (!/^[0-9]{1,3}$/.test(v.numero) || Number(v.numero) < 1) {
        ctx.addIssue({ code: 'custom', path: ['numero'], message: 'Elige un número de manzana' })
      }
    } else if (!v.tipo_zona) {
      ctx.addIssue({ code: 'custom', path: ['tipo_zona'], message: 'Elige el tipo de zona' })
    }
  })
type Valores = z.infer<typeof esquema>

const MENSAJE_EXITO: Record<Valores['region'], string> = {
  existente: 'Manzana propuesta al Director',
  ampliar: 'Manzana y ampliación de la región propuestas al Director',
  nueva: 'Manzana y región nueva propuestas al Director',
}

export function FormularioManzana({ regiones, poligono, ubicacion, onRegion, onProponer, onCerrar }: {
  regiones: RegionManzanaOutput[]
  poligono: Vertice[]
  ubicacion: string
  onRegion?: (id: number | undefined) => void
  onProponer: (datos: SolicitudManzana) => Promise<void>
  onCerrar?: () => void
}) {
  const queryClient = useQueryClient()
  const form = useForm<Valores>({
    mode: 'onTouched',
    resolver: zodResolver(esquema),
    defaultValues: { objetivo: '', region: 'existente', numero: '', tipo_zona: '', nombre_region: '', motivo: '' },
  })
  const [objetivo, numero, region] = useWatch({ control: form.control, name: ['objetivo', 'numero', 'region'] })
  const sugerida = regiones[0]
  const elegida = regiones.find((r) => String(r.id) === objetivo) ?? sugerida
  const siguiente = elegida?.siguiente_numero

  // El contorno de la región elegida (o la sugerida) se dibuja en el mapa.
  useEffect(() => onRegion?.(elegida?.id), [elegida?.id, onRegion])
  // Si la región nueva ya usa el número elegido a mano, se borra para que se elija otro.
  useEffect(() => {
    if (numero && elegida?.ocupados.includes(Number(numero)) && form.getValues('numero') === numero) {
      form.setValue('numero', '')
    }
  }, [elegida, numero, form])

  const enviar = async (v: Valores) => {
    try {
      const nueva = v.region === 'nueva'
      const datos = SolicitudManzana.parse({
        objetivo: Number(v.objetivo),
        region: v.region,
        numero: nueva ? 1 : Number(v.numero),
        ...(nueva && { tipo_zona: v.tipo_zona, nombre_region: v.nombre_region || undefined }),
        poligono,
        motivo: v.motivo,
      })
      await onProponer(datos)
      await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
      onCerrar?.()
      toast.success(MENSAJE_EXITO[v.region])
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
        <CampoSugerido
          control={form.control}
          name="objetivo"
          titulo={region === 'nueva' ? 'Zona de la región nueva: la de la región más cercana' : 'Región'}
          sugerida={sugerida && { valor: String(sugerida.id), etiqueta: etiquetaRegion(sugerida, ubicacion) }}
          otra="Otra región"
          opciones={regiones.map((r) => ({ valor: String(r.id), etiqueta: r.nombre, detalle: distanciaRegion(r, ubicacion) }))}
          buscar="Buscar región, p. ej. 02-28 o 182-2"
        />
        <GrupoRadios
          control={form.control}
          name="region"
          titulo="¿Cómo queda la región?"
          opciones={OPCIONES_REGION}
          onCambiar={() => form.clearErrors()}
        />
        {region === 'nueva' ? (
          <>
            <p role="status" className="text-sd text-muted-foreground">
              La manzana será la 001 de la región nueva
            </p>
            <GrupoRadios
              control={form.control}
              name="tipo_zona"
              titulo="Tipo de zona"
              opciones={ZONAS}
              enLinea
            />
            <Campo
              control={form.control}
              name="nombre_region"
              etiqueta="Nombre de la región"
              opcional
              maxLength={120}
            />
          </>
        ) : (
          <CampoSugerido
            control={form.control}
            name="numero"
            titulo="Número de manzana"
            sugerida={siguiente != null ? { valor: String(siguiente), etiqueta: `${numeroManzana(siguiente)} · siguiente libre` } : undefined}
            otra="Otra manzana"
            opciones={numerosLibres(elegida?.ocupados ?? []).map((n) => ({ valor: String(n), etiqueta: numeroManzana(n) }))}
            buscar="Buscar número libre, p. ej. 27"
          />
        )}
        <Campo control={form.control} name="motivo" etiqueta="Motivo">
          {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
        </Campo>
        <ErrorFormulario enDialogo={!!onCerrar} mensaje={form.formState.errors.root?.message} />
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          {onCerrar && <Button type="button" variant="outline" onClick={onCerrar}>Cancelar</Button>}
          <Button type="submit" disabled={form.formState.isSubmitting || !elegida || poligono.length < 3}>
            Enviar propuesta
          </Button>
        </div>
      </form>
    </Form>
  )
}

function GrupoRadios<T extends FieldValues>({
  control,
  name,
  titulo,
  opciones,
  enLinea = false,
  onCambiar,
}: {
  control: Control<T>
  name: FieldPath<T>
  titulo: string
  opciones: readonly { valor: string; etiqueta: string; ayuda?: string }[]
  enLinea?: boolean
  onCambiar?: () => void
}) {
  const id = useId()
  const { field, fieldState } = useController({ control, name })
  const error = fieldState.error?.message
  return (
    <fieldset className="flex flex-col gap-2" aria-describedby={error ? `${id}-error` : undefined}>
      <legend className="mb-2 text-sm leading-none font-medium">{titulo}</legend>
      <div className={enLinea ? 'flex flex-wrap gap-x-6 gap-y-2' : 'flex flex-col gap-2'}>
        {opciones.map((o) => {
          const ayudaId = o.ayuda ? `${id}-${o.valor}-ayuda` : undefined
          return (
            <div key={o.valor} className="flex flex-col gap-1">
              <label className="flex items-center gap-2 text-b1">
                <input
                  type="radio"
                  name={id}
                  value={o.valor}
                  checked={field.value === o.valor}
                  onChange={() => {
                    field.onChange(o.valor)
                    onCambiar?.()
                  }}
                  aria-describedby={ayudaId}
                  aria-invalid={!!error}
                  className="size-5 shrink-0 accent-primary"
                />
                {o.etiqueta}
              </label>
              {o.ayuda && (
                <p id={ayudaId} className="pl-7 text-sd text-muted-foreground">
                  {o.ayuda}
                </p>
              )}
            </div>
          )
        })}
      </div>
      <p id={`${id}-error`} role={error ? 'alert' : undefined} className="min-h-5 text-sd text-destructive">
        {error}
      </p>
    </fieldset>
  )
}
